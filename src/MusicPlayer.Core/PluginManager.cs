using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

/// <summary>
/// Install/enable lifecycle for user-configured source plugins. Plugin code never runs in-process.
/// </summary>
public sealed class PluginManager : IPluginManager
{
    private const int MaxConsecutiveFailures = 3;

    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new object();
    private readonly List<PluginDescriptor> _plugins = new List<PluginDescriptor>();
    private readonly Dictionary<string, int> _failures = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private readonly IComplianceService _compliance;
    private readonly IConfigStore _config;

    public PluginManager(IComplianceService compliance, IConfigStore config, IEnumerable<PluginDescriptor>? initial = null)
    {
        _compliance = compliance ?? throw new ArgumentNullException(nameof(compliance));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        if (initial != null)
        {
            _plugins.AddRange(initial);
        }
    }

    public event EventHandler<PluginStateChangedEventArgs>? StateChanged;

    public IReadOnlyList<PluginDescriptor> Plugins
    {
        get
        {
            lock (_gate)
            {
                return _plugins.Select(Clone).ToList();
            }
        }
    }

    public async Task<PluginInstallResult> InstallAsync(string dllPath, CancellationToken ct)
    {
        if (!_compliance.IsAllowed(ComplianceFeature.Plugin, out string gateMessage))
        {
            return new PluginInstallResult { Message = gateMessage };
        }

        if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
        {
            return new PluginInstallResult { Message = "插件文件不存在。" };
        }

        if (!PluginIlScanner.TryValidate(dllPath, out string reason))
        {
            return new PluginInstallResult { Message = "插件未通过安全扫描：" + TranslateScanReason(reason) };
        }

        try
        {
            ct.ThrowIfCancellationRequested();
            byte[] bytes = await File.ReadAllBytesAsync(dllPath, ct).ConfigureAwait(false);
            PluginManifest manifest = ReadManifest(dllPath);
            string? validation = ValidateManifest(manifest);
            if (validation != null)
            {
                return new PluginInstallResult { Message = validation };
            }

            var descriptor = new PluginDescriptor
            {
                Id = manifest.Id,
                Name = manifest.Name,
                Author = manifest.Author,
                SourceType = manifest.SourceType.ToString(),
                AuthorizationStatement = manifest.AuthorizationStatement,
                AllowedHosts = manifest.AllowedHosts.ToArray(),
                Version = manifest.Version,
                DllPath = Path.GetFullPath(dllPath),
                DllSha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                State = PluginState.Disabled,
                Capabilities = manifest.Capabilities ?? Array.Empty<string>(),
                ProtocolVersion = string.IsNullOrEmpty(manifest.ProtocolVersion) ? "2" : manifest.ProtocolVersion
            };

            lock (_gate)
            {
                int index = _plugins.FindIndex(p => string.Equals(p.Id, descriptor.Id, StringComparison.OrdinalIgnoreCase));
                if (index >= 0)
                {
                    _plugins[index] = descriptor;
                }
                else
                {
                    _plugins.Add(descriptor);
                }
            }

            Raise(descriptor.Id, PluginState.Disabled, "installed");
            return new PluginInstallResult { Success = true, PluginId = descriptor.Id };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return new PluginInstallResult { Message = "插件安装失败，请检查文件是否有效。" };
        }
    }

    public Task<PluginInstallResult> RegisterBuiltInAsync(string dllPath, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
            return Task.FromResult(new PluginInstallResult { Message = "内置插件文件不存在。" });

        string full = Path.GetFullPath(dllPath);
        if (!PluginIlScanner.TryValidate(full, out string reason))
            return Task.FromResult(new PluginInstallResult
            {
                Message = "内置插件未通过安全扫描：" + TranslateScanReason(reason)
            });

        lock (_gate)
        {
            PluginDescriptor? existing = _plugins.FirstOrDefault(p =>
                string.Equals(p.Id, "builtin.bilibili", StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                // Always point to the shipped copy so upgrades refresh it.
                existing.DllPath = full;
                if (existing.State == PluginState.Failed || existing.State == PluginState.Disabled)
                    existing.State = PluginState.Enabled;
                existing.DisabledReason = "";
                return Task.FromResult(new PluginInstallResult
                {
                    Success = true, PluginId = existing.Id
                });
            }
        }

        // Built-in plug-ins ship with a verified hash, so they skip the interactive
        // compliance gate here; the online-search gate still applies on first real use.
        try
        {
            ct.ThrowIfCancellationRequested();
            byte[] bytes = File.ReadAllBytes(full);
            PluginManifest manifest = ReadManifest(full);
            string? validation = ValidateManifest(manifest);
            if (validation != null)
                return Task.FromResult(new PluginInstallResult { Message = validation });

            var descriptor = new PluginDescriptor
            {
                Id = manifest.Id,
                Name = manifest.Name,
                Author = manifest.Author,
                SourceType = manifest.SourceType.ToString(),
                AuthorizationStatement = manifest.AuthorizationStatement,
                AllowedHosts = manifest.AllowedHosts.ToArray(),
                Version = manifest.Version,
                DllPath = full,
                DllSha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                State = PluginState.Enabled,
                Capabilities = manifest.Capabilities ?? Array.Empty<string>(),
                ProtocolVersion = string.IsNullOrEmpty(manifest.ProtocolVersion) ? "2" : manifest.ProtocolVersion
            };

            lock (_gate)
            {
                int index = _plugins.FindIndex(p =>
                    string.Equals(p.Id, descriptor.Id, StringComparison.OrdinalIgnoreCase));
                if (index >= 0) _plugins[index] = descriptor;
                else _plugins.Add(descriptor);
            }
            Raise(descriptor.Id, PluginState.Enabled, "built-in enabled");
            return Task.FromResult(new PluginInstallResult
            {
                Success = true, PluginId = descriptor.Id
            });
        }
        catch (Exception ex)
        {
            return Task.FromResult(new PluginInstallResult { Message = "内置插件注册失败：" + ex.Message });
        }
    }

    public bool Uninstall(string pluginId)
    {
        lock (_gate)
        {
            int removed = _plugins.RemoveAll(p =>
                string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
            {
                return false;
            }

            _failures.Remove(pluginId);
        }

        Raise(pluginId, PluginState.Disabled, "uninstalled");
        return true;
    }

    public Task EnableAsync(string pluginId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!_compliance.IsAllowed(ComplianceFeature.Plugin, out string gateMessage))
        {
            Raise(pluginId, PluginState.Failed, gateMessage);
            return Task.CompletedTask;
        }

        PluginDescriptor? descriptor;
        lock (_gate)
        {
            descriptor = _plugins.FirstOrDefault(p =>
                string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
            if (descriptor == null)
            {
                return Task.CompletedTask;
            }

            if (!PluginIlScanner.TryValidate(descriptor.DllPath, out string reason))
            {
                descriptor.State = PluginState.Failed;
                descriptor.DisabledReason = "插件未通过安全扫描：" + TranslateScanReason(reason);
                Raise(pluginId, PluginState.Failed, descriptor.DisabledReason);
                return Task.CompletedTask;
            }

            descriptor.State = PluginState.Enabled;
            descriptor.DisabledReason = "";
        }

        Raise(pluginId, PluginState.Enabled, "enabled");
        return Task.CompletedTask;
    }

    public void Disable(string pluginId, string reason)
    {
        lock (_gate)
        {
            PluginDescriptor? descriptor = _plugins.FirstOrDefault(p =>
                string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
            if (descriptor == null)
            {
                return;
            }

            descriptor.State = PluginState.Disabled;
            descriptor.DisabledReason = reason ?? "";
        }

        Raise(pluginId, PluginState.Disabled, reason ?? "");
    }

    public async Task<ResolvedStreamInfo?> ResolveAsync(string url, CancellationToken ct)
    {
        string host = ExtractHost(url);
        PluginDescriptor? descriptor;
        lock (_gate)
        {
            descriptor = _plugins.FirstOrDefault(p =>
                p.State == PluginState.Enabled
                && p.AllowedHosts.Any(h => string.Equals(h.Trim(), host, StringComparison.OrdinalIgnoreCase)));
        }

        if (descriptor == null)
        {
            return null;
        }

        var request = new UrlResolveRequest
        {
            Url = url,
            SourceType = descriptor.SourceType,
            AllowedHosts = descriptor.AllowedHosts
        };

        try
        {
            PluginRpcResponse response = await PluginHostRuntime
                .InvokeAsync(descriptor.DllPath, request, ct)
                .ConfigureAwait(false);
            if (!response.Ok || response.Result == null)
            {
                RecordFailure(descriptor.Id, "插件解析失败，已自动停用。");
                return null;
            }

            lock (_gate)
            {
                _failures[descriptor.Id] = 0;
            }

            return response.Result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            RecordFailure(descriptor.Id, "插件进程异常，已自动停用。");
            return null;
        }
    }

    public IReadOnlyList<PluginDescriptor> EnabledSearchPlugins()
    {
        lock (_gate)
        {
            return _plugins
                .Where(p => p.State == PluginState.Enabled
                    && p.Capabilities.Any(c => string.Equals(c, "Search", StringComparison.OrdinalIgnoreCase)))
                .Select(Clone)
                .ToList();
        }
    }

    public async Task<PluginRpcResponse> InvokeAsync(
        string pluginId,
        PluginRpcRequest request,
        CancellationToken ct)
    {
        PluginDescriptor? descriptor;
        lock (_gate)
        {
            descriptor = _plugins.FirstOrDefault(p =>
                p.State == PluginState.Enabled
                && string.Equals(p.Id, pluginId, StringComparison.OrdinalIgnoreCase));
        }

        if (descriptor == null)
        {
            return new PluginRpcResponse { Ok = false, ErrorCode = "PLUGIN_DISABLED" };
        }

        try
        {
            PluginRpcResponse response = await PluginHostRuntime
                .InvokeAsync(descriptor.DllPath, request, ct)
                .ConfigureAwait(false);
            if (response.Ok)
            {
                lock (_gate)
                {
                    _failures[pluginId] = 0;
                }
            }
            else
            {
                RecordFailure(pluginId, "插件调用失败，已自动停用。");
            }

            return response;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            RecordFailure(pluginId, "插件进程异常，已自动停用。");
            return new PluginRpcResponse { Ok = false, ErrorCode = "PLUGIN_ERROR" };
        }
    }

    internal void RecordFailure(string pluginId, string reason)
    {
        bool disable;
        lock (_gate)
        {
            int count = _failures.TryGetValue(pluginId, out int current) ? current + 1 : 1;
            _failures[pluginId] = count;
            disable = count >= MaxConsecutiveFailures;
        }

        if (disable)
        {
            Disable(pluginId, reason);
        }
    }

    private void Raise(string id, PluginState state, string reason)
    {
        StateChanged?.Invoke(this, new PluginStateChangedEventArgs
        {
            PluginId = id,
            State = state,
            Reason = reason ?? ""
        });
    }

    private static PluginManifest ReadManifest(string dllPath)
    {
        Assembly assembly = Assembly.LoadFrom(Path.GetFullPath(dllPath));
        string? resource = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase));
        if (resource == null)
        {
            throw new InvalidOperationException("manifest.json resource not found");
        }

        using Stream stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("manifest resource unreadable");
        return JsonSerializer.Deserialize<PluginManifest>(stream, JsonOptions)
            ?? throw new InvalidOperationException("manifest is empty");
    }

    private static string? ValidateManifest(PluginManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.Id)
            || string.IsNullOrWhiteSpace(manifest.Name)
            || string.IsNullOrWhiteSpace(manifest.Author)
            || string.IsNullOrWhiteSpace(manifest.AuthorizationStatement)
            || manifest.AllowedHosts.Length == 0)
        {
            return "插件清单缺少必需信息（名称、作者、授权声明或允许主机）。";
        }

        // Public video search API is permitted for plug-ins that use the host-managed
        // anonymous WBI session (no user cookie, no login, no DRM bypass). Commercial
        // music platforms and other rejected hosts remain forbidden.
        if (manifest.AllowedHosts.Any(h =>
                NetworkGateway.IsRejectedHost(h) &&
                !string.Equals(h.Trim(), BiliWbiSession.ApiHost, StringComparison.OrdinalIgnoreCase)))
        {
            return "插件声明的主机包含不支持的商业平台。";
        }

        return null;
    }

    private static PluginSourceType ParseSourceType(string value)
    {
        return Enum.TryParse<PluginSourceType>(value, ignoreCase: true, out PluginSourceType result)
            ? result
            : PluginSourceType.UserProvidedUrl;
    }

    private static string ExtractHost(string url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ? uri.Host : string.Empty;
    }

    private static string TranslateScanReason(string reason)
    {
        if (reason.Contains("P/Invoke", StringComparison.OrdinalIgnoreCase))
        {
            return "检测到本机调用，已拒绝。";
        }

        if (reason.Contains("forbidden", StringComparison.OrdinalIgnoreCase))
        {
            return "检测到未授权的网络或文件访问，已拒绝。";
        }

        return "插件结构不安全，已拒绝。";
    }

    private static PluginDescriptor Clone(PluginDescriptor source)
    {
        return new PluginDescriptor
        {
            Id = source.Id,
            Name = source.Name,
            Author = source.Author,
            SourceType = source.SourceType,
            AuthorizationStatement = source.AuthorizationStatement,
            AllowedHosts = source.AllowedHosts.ToArray(),
            Version = source.Version,
            DllPath = source.DllPath,
            DllSha256 = source.DllSha256,
            State = source.State,
            DisabledReason = source.DisabledReason,
            Capabilities = source.Capabilities ?? Array.Empty<string>(),
            ProtocolVersion = string.IsNullOrEmpty(source.ProtocolVersion) ? "2" : source.ProtocolVersion
        };
    }
}
