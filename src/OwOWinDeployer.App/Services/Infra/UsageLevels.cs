using OwOWinDeployer.Core.Models;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>How much of the app is shown. Each level includes the ones before it. A level only hides
/// pages and software categories: it grants nothing and is no protection.</summary>
public enum UsageLevel { Basic, Standard, Full }

public static class UsageLevels
{
    public static string Key(UsageLevel level) => level.ToString().ToLowerInvariant();

    /// <summary>The stored level, or null when none is stored or the value is unknown.</summary>
    public static UsageLevel? Parse(string? key)
        => Enum.GetValues<UsageLevel>().Cast<UsageLevel?>().FirstOrDefault(l => Key(l!.Value) == key);

    /// <summary>Installs from before there were levels keep what they showed and are not asked. Returns null
    /// for a level already stored and for a first run.</summary>
    public static UsageLevel? FromEarlierVersion(AppSettings s)
    {
        if (Parse(s.UsageLevel) != null || (s.LastWelcomedVersion == null && !s.DeveloperMode)) return null;
        return s.DeveloperMode ? UsageLevel.Full : UsageLevel.Basic;
    }

    /// <summary>Whether the software is listed at a level: its category's, or any for an everyday tool.</summary>
    public static bool Shows(UsageLevel level, CatalogItem item) => item.Everyday || level >= OfCategory(item.Category);

    /// <summary>The level from which a software category is shown.</summary>
    public static UsageLevel OfCategory(string category) => category.ToLowerInvariant() switch
    {
        "office" or "games" or "system" or "media" or "browser" => UsageLevel.Basic,
        "tools" or "hwmon" => UsageLevel.Standard,
        _ => UsageLevel.Full,
    };
}
