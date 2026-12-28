using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Media.Control;

namespace OwOWinDeployer.App.Services.Audio;

/// <summary>Which song is playing, as "title - artist". Asks Windows first; some players do not report there but show
/// the song as the title of their window.</summary>
public static class SongTitle
{
    /// <summary>Process and window class of players whose window title is "title - artist".</summary>
    private static readonly (string Process, string WindowClass)[] Players = { ("cloudmusic", "OrpheusBrowserHost") };

    public static async Task<string?> ReadAsync()
    {
        var (title, artist) = await ReadPlayerAsync();
        return title == null ? FromWindow() : string.IsNullOrWhiteSpace(artist) ? title : $"{title} - {artist}";
    }

    internal static async Task<(string? Title, string? Artist)> ReadPlayerAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            foreach (var session in manager.GetSessions())
            {
                if (session.GetPlaybackInfo()?.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) continue;
                var song = await session.TryGetMediaPropertiesAsync();
                if (!string.IsNullOrWhiteSpace(song?.Title)) return (song.Title, song.Artist);
            }
        }
        catch { /* not available on this Windows, or the player just closed */ }
        return default;
    }

    private static string? FromWindow()
    {
        string? found = null;
        EnumWindows((window, _) =>
        {
            var text = new StringBuilder(256);
            if (GetClassName(window, text, text.Capacity) == 0) return true;
            var name = text.ToString();
            if (!Players.Any(p => p.WindowClass == name)) return true;
            GetWindowThreadProcessId(window, out var id);
            try
            {
                using var process = Process.GetProcessById((int)id);
                if (!Players.Contains((process.ProcessName.ToLowerInvariant(), name))) return true;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return true; }
            GetWindowText(window, text.Clear(), text.Capacity);
            // Without the separator it is the name of the player.
            if (!text.ToString().Contains(" - ")) return true;
            found = text.ToString();
            return false;
        }, IntPtr.Zero);
        return found;
    }

    private delegate bool WindowFound(IntPtr window, IntPtr extra);
    [DllImport("user32.dll")] private static extern bool EnumWindows(WindowFound found, IntPtr extra);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder text, int length);
}
