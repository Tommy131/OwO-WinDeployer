using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Infra;

namespace OwOWinDeployer.App.Services.Audio;

/// <summary>The moods the user corrected. The file holds a fingerprint of each song instead of its name, so it does
/// not tell what somebody listens to.</summary>
public static class SongMoods
{
    private const int Most = 2000;
    private static readonly object Gate = new();
    private static string _file = Path.Combine(AppPaths.DataRoot, "song-moods.json");
    private static Dictionary<string, string>? _moods;

    /// <summary>For tests: another file, and nothing remembered.</summary>
    internal static void Use(string file) { lock (Gate) (_file, _moods) = (file, null); }

    public static int Count { get { lock (Gate) return Moods.Count; } }

    private static Dictionary<string, string> Moods
    {
        get
        {
            if (_moods != null) return _moods;
            try { _moods = File.Exists(_file) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_file)) : null; }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { AuditLog.Warn("无法读取歌曲情绪记录：" + e.Message); }
            return _moods ??= new();
        }
    }

    public static MusicMood? Get(string song)
    {
        lock (Gate) return Moods.TryGetValue(Fingerprint(song), out var mood) && Enum.TryParse<MusicMood>(mood, out var known) && known != MusicMood.Unknown ? known : null;
    }

    /// <summary>Remember a mood; null forgets the song.</summary>
    public static void Set(string song, MusicMood? mood)
    {
        lock (Gate)
        {
            var key = Fingerprint(song);
            if (mood is { } known and not MusicMood.Unknown)
            {
                // Dictionaries keep their order as long as nothing is removed; good enough to drop an old one.
                if (Moods.Count >= Most && !Moods.ContainsKey(key)) Moods.Remove(Moods.Keys.First());
                Moods[key] = known.ToString();
            }
            else if (!Moods.Remove(key)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                File.WriteAllText(_file + ".tmp", JsonSerializer.Serialize(Moods));
                File.Move(_file + ".tmp", _file, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AuditLog.Warn("无法保存歌曲情绪记录：" + e.Message); }
        }
    }

    /// <summary>The same for small differences in spacing and capitals.</summary>
    public static string Fingerprint(string song)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Regex.Replace(song.Normalize(NormalizationForm.FormKC), @"\s+", " ").Trim().ToLowerInvariant())), 0, 12);
}
