using System.Security.Cryptography;
using System.Text;
using MusicPlayer.PluginAbstractions;

namespace MusicPlayer.Core;

/// <summary>
/// Disk-first cover cache with a 32-entry memory LRU. Never generates placeholder art;
/// failure returns null so the UI can render its own placeholder.
/// </summary>
public sealed class CoverCache : ICoverCache
{
    private const long MaxDiskBytes = 64L * 1024L * 1024L;
    private const int MaxMemoryEntries = 32;

    private readonly object _gate = new object();
    private readonly LinkedList<string> _memory = new LinkedList<string>();
    private readonly Dictionary<string, LinkedListNode<string>> _nodes =
        new Dictionary<string, LinkedListNode<string>>(StringComparer.OrdinalIgnoreCase);
    private readonly INetworkGateway _gateway;
    private readonly IConfigStore _config;
    private readonly string _directory;

    public CoverCache(INetworkGateway gateway, IConfigStore config, string? directory = null)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _directory = string.IsNullOrWhiteSpace(directory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "YoMusicPlayer", "cache", "covers")
            : directory;
    }

    public async Task<string?> GetCoverPathAsync(string coverUrl, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(coverUrl) || !_config.Load().Cover.Enabled)
        {
            return null;
        }

        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(coverUrl))).ToLowerInvariant();
        string path = Path.Combine(_directory, key + ".img");
        lock (_gate)
        {
            if (_nodes.ContainsKey(key) && File.Exists(path))
            {
                Touch(key);
                return path;
            }
        }

        if (File.Exists(path))
        {
            lock (_gate)
            {
                Touch(key);
            }

            return path;
        }

        try
        {
            string host = Uri.TryCreate(coverUrl, UriKind.Absolute, out Uri? uri)
                ? uri.Host
                : "";
            string[] allowed = _config.Load().UserAllowedHosts
                .Where(h => string.Equals(h.Trim(), host, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (allowed.Length == 0)
            {
                return null;
            }

            FetchResult result = await _gateway.FetchAsync(new FetchRequest
            {
                Url = coverUrl,
                MaxBytes = _config.Load().Cover.MaxBytes
            }, allowed, ct).ConfigureAwait(false);
            if (!result.OkStatus() || result.Bytes.Length == 0)
            {
                return null;
            }

            Directory.CreateDirectory(_directory);
            File.WriteAllBytes(path, result.Bytes);
            lock (_gate)
            {
                Touch(key);
                TrimMemory();
            }

            TrimDisk();
            return path;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _memory.Clear();
            _nodes.Clear();
        }

        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    private void Touch(string key)
    {
        if (_nodes.TryGetValue(key, out LinkedListNode<string>? node))
        {
            _memory.Remove(node);
            _memory.AddFirst(node);
            return;
        }

        _nodes[key] = _memory.AddFirst(key);
    }

    private void TrimMemory()
    {
        while (_memory.Count > MaxMemoryEntries)
        {
            LinkedListNode<string>? last = _memory.Last;
            if (last == null)
            {
                break;
            }

            _memory.Remove(last);
            _nodes.Remove(last.Value);
        }
    }

    private void TrimDisk()
    {
        try
        {
            var files = new DirectoryInfo(_directory)
                .GetFiles("*.img")
                .OrderBy(f => f.LastWriteTimeUtc)
                .ToList();
            long total = files.Sum(f => f.Length);
            foreach (FileInfo file in files)
            {
                if (total <= MaxDiskBytes)
                {
                    break;
                }

                total -= file.Length;
                file.Delete();
            }
        }
        catch (Exception)
        {
            // Best effort.
        }
    }
}

internal static class FetchResultExtensions
{
    public static bool OkStatus(this FetchResult result)
    {
        return result.StatusCode >= 200 && result.StatusCode < 300;
    }
}
