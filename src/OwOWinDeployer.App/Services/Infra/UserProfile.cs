using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>Who uses the app: an optional nickname and picture stored in profile.json. Without a
/// nickname the name of the Windows account stands in, without a picture its first letter.</summary>
public static class UserProfile
{
    public const int LongestName = 24;
    private static readonly Lazy<ProfileStore> SharedStore = new(() =>
    {
        var store = new ProfileStore(Path.Combine(AppPaths.DataRoot, "profile.json"));
        store.Changed += () =>
        {
            if (Application.Current?.Dispatcher is { } dispatcher && !dispatcher.CheckAccess())
                dispatcher.BeginInvoke(new Action(() => Changed?.Invoke()));
            else Changed?.Invoke();
        };
        return store;
    });

    internal static ProfileStore Store => SharedStore.Value;

    public static string WindowsUser => Environment.UserName;
    public static string Computer => Environment.MachineName;

    /// <summary>What the user calls themself here; null when not set.</summary>
    public static string? Nickname => Store.Profile.Name;
    public static ImageSource? Picture => Store.Profile.Picture;
    public static string DisplayName => Nickname ?? WindowsUser;
    /// <summary>The account and the computer, without repeating the name above it.</summary>
    public static string Detail => Nickname == null ? Computer : $"{WindowsUser} · {Computer}";

    public static event Action? Changed;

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
        const int Side = ProfileStore.PictureSide;
        BitmapSource result = side <= Side ? cut : new TransformedBitmap(cut, new ScaleTransform((double)Side / side, (double)Side / side));
        result.Freeze();
        return result;
    }

    /// <summary>Throws when the file cannot be written; then nothing has changed.</summary>
    internal static void Save(string? nickname, BitmapSource? picture, bool editName, bool editPicture)
        => Store.Save(nickname, picture, editName, editPicture);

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
