using System.Text;

namespace MusicPlayer.Core;

/// <summary>
/// Process-wide bootstrap. Call once from the UI entry point before any tag parsing.
/// </summary>
public static class AppBootstrap
{
    private static readonly object Gate = new object();
    private static bool _initialized;

    public static void Init()
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _initialized = true;
        }
    }
}
