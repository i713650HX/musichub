using System.Globalization;
using System.Text;

namespace MusicPlayer.Core;

/// <summary>
/// Small local rolling logger. All emitted text is ASCII English by design.
/// </summary>
public sealed class AppLogger
{
    public const long MaxFileBytes = 1024L * 1024L;

    private readonly object _gate = new object();
    private readonly string _directory;
    private readonly string _filePath;

    public AppLogger()
        : this(DefaultDirectory())
    {
    }

    public AppLogger(string directory)
    {
        _directory = string.IsNullOrWhiteSpace(directory) ? DefaultDirectory() : directory;
        _filePath = Path.Combine(_directory, "player.log");
    }

    public string FilePath => _filePath;

    public void Info(string message)
    {
        Write("INFO", message, null);
    }

    public void Warn(string message)
    {
        Write("WARN", message, null);
    }

    public void Error(string message, Exception? exception = null)
    {
        Write("ERROR", message, exception);
    }

    private static string DefaultDirectory()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(root))
        {
            root = AppContext.BaseDirectory;
        }

        return Path.Combine(root, "YoMusicPlayer", "logs");
    }

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            string detail = message ?? string.Empty;
            if (exception != null)
            {
                detail += " | " + exception.GetType().Name + ": " + exception.Message;
            }

            string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                + " [" + level + "] " + ToAscii(detail) + Environment.NewLine;
            byte[] bytes = new UTF8Encoding(false).GetBytes(line);

            lock (_gate)
            {
                Directory.CreateDirectory(_directory);
                RollIfNeeded(bytes.Length);
                using var stream = new FileStream(_filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                stream.Write(bytes, 0, bytes.Length);
            }
        }
        catch (Exception)
        {
            // Logging must never break playback or import.
        }
    }

    private void RollIfNeeded(int incomingBytes)
    {
        if (!File.Exists(_filePath))
        {
            return;
        }

        long length = new FileInfo(_filePath).Length;
        if (length + incomingBytes <= MaxFileBytes)
        {
            return;
        }

        long keep = MaxFileBytes / 2;
        using var stream = new FileStream(_filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        long skip = Math.Max(0, length - keep);
        stream.Position = skip;
        var buffer = new byte[keep];
        int read = stream.Read(buffer, 0, buffer.Length);
        stream.SetLength(0);
        stream.Position = 0;
        stream.Write(buffer, 0, read);
        stream.Flush(true);
    }

    private static string ToAscii(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            builder.Append(c < 128 && !char.IsControl(c) ? c : '?');
        }

        return builder.ToString();
    }
}
