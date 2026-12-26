using System.Globalization;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>Numbers, sizes and dates on screen are written the way the app's language writes them, not the way the
/// system does: a German page says "1.234,5". Whatever goes into a file or over a connection has to be written and
/// read with the invariant culture.</summary>
public static class DisplayCulture
{
    // Taken before anything is changed.
    private static readonly CultureInfo Windows = CultureInfo.CurrentCulture;
    private static bool _following;

    /// <summary>The system's own settings where they are in the chosen language (they may be the user's own), else the
    /// usual ones of that language.</summary>
    public static CultureInfo For(string language, CultureInfo system)
        => system.TwoLetterISOLanguageName == language ? system
         : CultureInfo.GetCultureInfo(language switch { Lang.Zh => "zh-CN", Lang.De => "de-DE", _ => "en-US" });

    /// <summary>Applies it now and after every language switch. Call before the first page is built, so that this
    /// runs before the pages refresh their texts.</summary>
    public static void Follow()
    {
        if (!_following) Localizer.CultureChanged += Apply;
        _following = true;
        Apply();
    }

    private static void Apply()
        => CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = For(Localizer.Current, Windows);
}
