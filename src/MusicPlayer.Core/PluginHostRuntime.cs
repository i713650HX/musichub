using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

/// <summary>
/// Plugin loader and the same-EXE --plugin-host process role. The plugin only references
/// PluginAbstractions; Core never loads plugin code into the UI process.
/// </summary>
public static class PluginLoader
{
    public static ISourcePlugin Load(string dllPath, string? entryTypeFullName = null)
    {
        if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
        {
            throw new FileNotFoundException("plugin assembly not found", dllPath);
        }

        System.Reflection.Assembly assembly = System.Reflection.Assembly.LoadFrom(Path.GetFullPath(dllPath));
        Type? type = null;
        if (!string.IsNullOrWhiteSpace(entryTypeFullName))
        {
            type = assembly.GetType(entryTypeFullName, throwOnError: false);
        }
        else
        {
            type = assembly.GetTypes().FirstOrDefault(t =>
                typeof(ISourcePlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);
        }

        if (type == null)
        {
            throw new InvalidOperationException("ISourcePlugin implementation not found");
        }

        return (ISourcePlugin)(Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("plugin activation failed"));
    }

    public static bool SupportsSearch(ISourcePlugin plugin)
    {
        return plugin is ISearchSourcePlugin search && (search.Capabilities?.Search ?? false);
    }
}

public static class PluginHostRuntime
{
    private const string HostArgument = "--plugin-host";
    private const int MaxMessageBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan RpcTimeout = TimeSpan.FromSeconds(8);
    private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static bool IsHostInvocation(string[] args)
    {
        return args != null && args.Length >= 3
            && string.Equals(args[0], HostArgument, StringComparison.Ordinal);
    }

    public static void Run(string[] args)
    {
        if (!IsHostInvocation(args))
        {
            return;
        }

        string dllPath = args[1];
        string pipeName = args[2];
        ISourcePlugin plugin;
        try
        {
            plugin = PluginLoader.Load(dllPath);
        }
        catch (Exception)
        {
            return;
        }

        try
        {
            using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1);
            server.WaitForConnection();
            using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true)
            {
                AutoFlush = true
            };

            string? line;
            while ((line = ReadLimitedLine(reader)) != null)
            {
                PluginRpcRequest? request = null;
                try
                {
                    request = JsonSerializer.Deserialize<PluginRpcRequest>(line, JsonOptions);
                    if (request == null)
                    {
                        continue;
                    }

                    if (request.Method == "shutdown")
                    {
                        break;
                    }

                    PluginRpcResponse response = Dispatch(plugin, request);
                    writer.WriteLine(JsonSerializer.Serialize(response, JsonOptions));
                }
                catch (Exception ex)
                {
                    writer.WriteLine(JsonSerializer.Serialize(new PluginRpcResponse
                    {
                        Id = request?.Id ?? 0,
                        Ok = false,
                        ErrorCode = "PLUGIN_ERROR",
                        Message = ex.GetType().Name
                    }, JsonOptions));
                }
            }
        }
        catch (Exception)
        {
            // Host process exits silently; PluginManager already disabled the plugin.
        }
    }

    private static string? ReadLimitedLine(StreamReader reader)
    {
        var builder = new StringBuilder();
        while (!reader.EndOfStream)
        {
            char c = (char)reader.Read();
            if (c == '\n')
            {
                break;
            }

            builder.Append(c);
            if (builder.Length > MaxMessageBytes)
            {
                return null;
            }
        }

        return builder.Length == 0 && reader.EndOfStream ? null : builder.ToString();
    }

    private static PluginRpcResponse Dispatch(ISourcePlugin plugin, PluginRpcRequest request)
    {
        var response = new PluginRpcResponse { Id = request.Id };
        var search = plugin as ISearchSourcePlugin;
        switch (request.Method)
        {
            case "hello":
                response.Ok = true;
                break;

            case "capabilities":
                response.Ok = true;
                response.Capabilities = search?.Capabilities ?? new PluginCapabilities { Resolve = true };
                break;

            case "resolve" when request.Params != null:
                response.Result = plugin.Resolve(request.Params);
                response.Ok = response.Result != null;
                if (!response.Ok)
                {
                    response.ErrorCode = "NOT_HANDLED";
                }

                break;

            case "search_request" when search != null && request.Query != null:
                response.FetchRequest = search.BuildSearchRequest(request.Query);
                response.Ok = response.FetchRequest != null;
                if (!response.Ok)
                {
                    response.ErrorCode = "NOT_SUPPORTED";
                }

                break;

            case "search_parse" when search != null && request.FetchResult != null && request.Query != null:
                response.Page = search.ParseSearchResponse(request.FetchResult, request.Query);
                response.Ok = response.Page != null;
                if (!response.Ok)
                {
                    response.ErrorCode = "PARSE_FAILED";
                }

                break;

            case "playinfo_request" when search != null:
                response.FetchRequest = search.BuildPlayInfoRequest(request.ItemId);
                response.Ok = response.FetchRequest != null;
                if (!response.Ok)
                {
                    response.ErrorCode = "NOT_SUPPORTED";
                }

                break;

            case "playinfo_parse" when search != null && request.FetchResult != null:
                response.PlayInfo = search.ParsePlayInfoResponse(request.FetchResult, request.ItemId);
                response.Ok = response.PlayInfo != null;
                if (!response.Ok)
                {
                    response.ErrorCode = "PARSE_FAILED";
                }

                break;

            default:
                response.Ok = false;
                response.ErrorCode = "BAD_METHOD";
                break;
        }

        return response;
    }

    public static Task<PluginRpcResponse> InvokeAsync(
        string dllPath,
        UrlResolveRequest request,
        CancellationToken ct)
    {
        return InvokeAsync(dllPath, new PluginRpcRequest
        {
            Id = 1,
            Method = "resolve",
            Params = request
        }, ct);
    }

    public static async Task<PluginRpcResponse> InvokeAsync(
        string dllPath,
        PluginRpcRequest request,
        CancellationToken ct)
    {
        string pipeName = "yo-music-" + Guid.NewGuid().ToString("N");
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return Failure("HOST_UNAVAILABLE");
        }

        Process? process = null;
        IntPtr job = IntPtr.Zero;
        try
        {
            var start = new ProcessStartInfo(exePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add(HostArgument);
            start.ArgumentList.Add(dllPath);
            start.ArgumentList.Add(pipeName);
            process = Process.Start(start);
            if (process == null)
            {
                return Failure("HOST_START_FAILED");
            }

            job = WindowsJobObject.Create();
            WindowsJobObject.Assign(job, process.Handle);

            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            using var timeout = new CancellationTokenSource(RpcTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
            await client.ConnectAsync(linked.Token).ConfigureAwait(false);

            string json = JsonSerializer.Serialize(request, JsonOptions);
            byte[] bytes = Encoding.UTF8.GetBytes(json + "\n");
            if (bytes.Length > MaxMessageBytes)
            {
                return Failure("MESSAGE_TOO_LARGE");
            }

            await client.WriteAsync(bytes, linked.Token).ConfigureAwait(false);
            await client.FlushAsync(linked.Token).ConfigureAwait(false);

            using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, leaveOpen: true);
            string? responseLine = await reader.ReadLineAsync().ConfigureAwait(false);
            if (string.IsNullOrEmpty(responseLine))
            {
                return Failure("NO_RESPONSE");
            }

            return JsonSerializer.Deserialize<PluginRpcResponse>(responseLine, JsonOptions) ?? Failure("BAD_RESPONSE");
        }
        catch (OperationCanceledException)
        {
            return Failure("TIMEOUT");
        }
        catch (Exception ex)
        {
            return Failure(ex.GetType().Name.ToUpperInvariant());
        }
        finally
        {
            if (process != null)
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception)
                {
                    // Best effort cleanup.
                }

                process.Dispose();
            }

            WindowsJobObject.Close(job);
        }
    }

    private static PluginRpcResponse Failure(string code)
    {
        return new PluginRpcResponse { Ok = false, ErrorCode = code };
    }
}
