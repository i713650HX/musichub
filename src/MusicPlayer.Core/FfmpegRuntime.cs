using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace MusicPlayer.Core;

/// <summary>
/// Lazy extraction of the build-provided LGPL ffmpeg resource. No shell is used.
/// </summary>
public sealed class FfmpegRuntime : IFFmpegRuntime
{
    public const string FfmpegResourceName = "MusicPlayer.App.Resources.ffmpeg.exe";
    public const string FfprobeResourceName = "MusicPlayer.App.Resources.ffprobe.exe";
    public const string HashResourceName = "MusicPlayer.App.Resources.ffmpeg.exe.sha256";

    private const string DefaultVersion = "lgpl-7.0";

    private readonly Func<string, byte[]?> _resourceLoader;
    private readonly string _rootDirectory;
    private readonly object _gate = new object();
    private string? _extractedPath;
    private string? _message;

    public FfmpegRuntime()
        : this(LoadFromLoadedAssemblies, DefaultBinRoot())
    {
    }

    public FfmpegRuntime(Func<string, byte[]?> resourceLoader, string rootDirectory)
    {
        _resourceLoader = resourceLoader ?? (_ => null);
        _rootDirectory = string.IsNullOrWhiteSpace(rootDirectory) ? DefaultBinRoot() : rootDirectory;
    }

    public bool IsAvailable
    {
        get
        {
            lock (_gate)
            {
                return !string.IsNullOrEmpty(_extractedPath);
            }
        }
    }

    public string? Version => DefaultVersion;

    public bool EnsureExtractedAndVerified(out string? message)
    {
        lock (_gate)
        {
            if (!string.IsNullOrEmpty(_extractedPath))
            {
                message = null;
                return true;
            }

            byte[]? binary = null;
            byte[]? expectedHash = null;
            try
            {
                binary = _resourceLoader(FfmpegResourceName);
                expectedHash = _resourceLoader(HashResourceName);
            }
            catch (Exception)
            {
                binary = null;
            }

            if (binary == null || binary.Length == 0)
            {
                _message = "未找到内置的转码组件，转码功能已禁用。";
                message = _message;
                return false;
            }

            if (expectedHash == null || expectedHash.Length == 0)
            {
                _message = "缺少转码组件校验信息，转码功能已禁用。";
                message = _message;
                return false;
            }

            string expected = Encoding.UTF8.GetString(expectedHash).Trim();
            string actual = Convert.ToHexString(SHA256.HashData(binary));
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
            {
                _message = "转码组件校验失败，已停止使用以防篡改。";
                message = _message;
                return false;
            }

            try
            {
                string directory = Path.Combine(_rootDirectory, DefaultVersion);
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "ffmpeg.exe");
                File.WriteAllBytes(path, binary);
                _extractedPath = path;
                _message = null;
                message = null;
                return true;
            }
            catch (Exception)
            {
                _message = "转码组件解压失败，请检查本地目录权限。";
                message = _message;
                return false;
            }
        }
    }

    internal string? ExtractedPath
    {
        get
        {
            lock (_gate)
            {
                return _extractedPath;
            }
        }
    }

    /// <summary>
    /// Builds an argument line only. Caller starts the process with ArgumentList.
    /// </summary>
    public string BuildArgument(TranscodeJob job, string inputPath, string outputPath)
    {
        if (job == null)
        {
            throw new ArgumentNullException(nameof(job));
        }

        var builder = new StringBuilder();
        builder.Append("-nostdin -hide_banner -loglevel error -y -progress pipe:1 -i ");
        AppendQuoted(builder, inputPath);

        switch (job.OutputFormat.ToLowerInvariant())
        {
            case "flac":
                builder.Append(" -c:a flac");
                break;
            case "wav":
                builder.Append(" -c:a pcm_s16le");
                break;
            case "m4a":
                builder.Append(" -c:a aac -b:a ").Append(192).Append('k');
                break;
            case "aac":
                builder.Append(" -c:a aac -b:a ").Append(192).Append('k');
                break;
            case "ogg":
                builder.Append(" -c:a libvorbis -b:a ").Append(160).Append('k');
                break;
            default:
                builder.Append(" -c:a libmp3lame -b:a ").Append(192).Append('k');
                break;
        }

        builder.Append(' ');
        AppendQuoted(builder, outputPath);
        return builder.ToString();
    }

    public string BuildExtractAudioArgument(string inputPath, string outputPath, bool directCopy)
    {
        var builder = new StringBuilder();
        builder.Append("-nostdin -hide_banner -loglevel error -y -vn -i ");
        AppendQuoted(builder, inputPath);
        builder.Append(directCopy ? " -c:a copy " : " -c:a aac -b:a 128k ");
        AppendQuoted(builder, outputPath);
        return builder.ToString();
    }

    public async Task ExtractAudioAsync(
        string videoPath,
        string outputPath,
        IProgress<DownloadProgress>? progress,
        CancellationToken ct)
    {
        if (!EnsureExtractedAndVerified(out string? message))
        {
            throw new InvalidOperationException(message ?? "转码组件不可用。");
        }

        string? exe = ExtractedPath;
        if (string.IsNullOrEmpty(exe))
        {
            throw new InvalidOperationException("转码组件未就绪。");
        }

        progress?.Report(new DownloadProgress
        {
            Kind = DownloadProgressKind.Transcoding,
            Message = "正在提取音频。"
        });

        var failure = new List<string>();
        foreach (bool directCopy in new[] { true, false })
        {
            string arguments = BuildExtractAudioArgument(videoPath, outputPath, directCopy);
            var start = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            foreach (string argument in TranscodeService.SplitArguments(arguments))
            {
                start.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = start };
            process.Start();
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            if (process.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
            {
                return;
            }

            failure.Add(stderr.Result ?? "");
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
        }

        throw new InvalidOperationException("视频转音频失败，请检查源文件。");
    }

    private static void AppendQuoted(StringBuilder builder, string value)
    {
        string safe = value ?? string.Empty;
        builder.Append('"').Append(safe.Replace("\"", "\\\"", StringComparison.Ordinal)).Append('"');
    }

    private static string DefaultBinRoot()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "YoMusicPlayer", "bin", "ffmpeg");
    }

    private static byte[]? LoadFromLoadedAssemblies(string name)
    {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? resource = assembly.GetManifestResourceNames()
                .FirstOrDefault(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase));
            if (resource == null)
            {
                continue;
            }

            using Stream? stream = assembly.GetManifestResourceStream(resource);
            if (stream == null)
            {
                continue;
            }

            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        }

        return null;
    }
}
