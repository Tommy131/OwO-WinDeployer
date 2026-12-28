using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>Who uses the app: a nickname and a picture, both optional and only on this computer (profile.json). Without a
/// nickname the name of the Windows account stands in, without a picture its first letter.</summary>
public static class UserProfile
{
    public const int LongestName = 24;
    private const int Side = 256;
    private sealed class Stored { public string? Name { get; set; } public string? Picture { get; set; } }

    private static readonly string FilePath = Path.Combine(AppPaths.DataRoot, "profile.json");

    public static string WindowsUser => Environment.UserName;
    public static string Computer => Environment.MachineName;

    /// <summary>What the user calls themself here; null when not set.</summary>
    public static string? Nickname { get; private set; }
    public static ImageSource? Picture { get; private set; }
    public static string DisplayName => Nickname ?? WindowsUser;
    /// <summary>The account and the computer, without repeating the name above it.</summary>
    public static string Detail => Nickname == null ? Computer : $"{WindowsUser} · {Computer}";

    public static event Action? Changed;

    static UserProfile()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            var stored = JsonSerializer.Deserialize<Stored>(File.ReadAllText(FilePath));
            Nickname = Clean(stored?.Name);
            if (stored?.Picture is { Length: > 0 } picture) Picture = Decode(new MemoryStream(Convert.FromBase64String(picture)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException or NotSupportedException or ArgumentException) { }   // as if nothing were set
    }

    internal static string? Clean(string? name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name)) return null;
        var text = new System.Globalization.StringInfo(name);
        return text.LengthInTextElements > LongestName ? text.SubstringByTextElements(0, LongestName) : name;
    }

    /// <summary>Reads a picture and cuts a square from its middle. Throws when the file is no picture.</summary>
    public static BitmapSource Load(string file)
    {
        using var stream = File.OpenRead(file);
        return Square(Decode(stream));
    }

    private static BitmapSource Decode(Stream stream)
    {
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    internal static BitmapSource Square(BitmapSource source)
    {
        var side = Math.Min(source.PixelWidth, source.PixelHeight);
        var cut = new CroppedBitmap(source, new Int32Rect((source.PixelWidth - side) / 2, (source.PixelHeight - side) / 2, side, side));
        BitmapSource result = side <= Side ? cut : new TransformedBitmap(cut, new ScaleTransform((double)Side / side, (double)Side / side));
        result.Freeze();
        return result;
    }

    /// <summary>Throws when the file cannot be written; then nothing has changed.</summary>
    public static void Save(string? nickname, ImageSource? picture)
    {
        var stored = new Stored { Name = Clean(nickname) };
        if (picture is BitmapSource bitmap)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var bytes = new MemoryStream();
            encoder.Save(bytes);
            stored.Picture = Convert.ToBase64String(bytes.ToArray());
        }
        Directory.CreateDirectory(AppPaths.DataRoot);
        var draft = FilePath + ".tmp";
        File.WriteAllText(draft, JsonSerializer.Serialize(stored));
        File.Move(draft, FilePath, overwrite: true);
        (Nickname, Picture) = (stored.Name, picture);
        Changed?.Invoke();
    }

    /// <summary>The first character, as a person would see it: 陈, É, or a whole emoji.</summary>
    internal static string Initial(string name)
        => name.Trim() is { Length: > 0 } text ? System.Globalization.StringInfo.GetNextTextElement(text).ToUpperInvariant() : "?";

    // White reads on both ends of every pair.
    internal static readonly (string From, string To)[] Tints =
    {
        ("#3D72CF", "#2C4FA3"), ("#23805A", "#1A6147"), ("#8A5CC2", "#5F3D96"), ("#B0567F", "#843A5E"),
        ("#A8622A", "#7C441A"), ("#2B7F8C", "#1D5B67"), ("#5F6FA8", "#434F80"), ("#9C5151", "#733838"),
    };

    /// <summary>The same name always gets the same colours, also after a restart (string.GetHashCode would not do).</summary>
    internal static (string From, string To) Tint(string name)
        => Tints[name.Trim().Aggregate(17u, (sum, letter) => sum * 31 + letter) % (uint)Tints.Length];
}
