using System.Text.RegularExpressions;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>Puts the names into what a pet says and writes: <c>{user}</c> is what it calls the user, <c>{me}</c> its own name.</summary>
public static partial class PetWords
{
    public const int MostLetters = 24;

    /// <summary>At most <see cref="MostLetters"/> long, without cutting an emoji in half.</summary>
    internal static string? Shorten(string? name)
    {
        if (name == null || name.Length <= MostLetters) return name;
        var end = 0;
        foreach (var start in System.Globalization.StringInfo.ParseCombiningCharacters(name)) if (start <= MostLetters) end = start;
        return name[..end];
    }

    /// <summary>Without a name for the user, an address such as "Hello, {user}!" is left out, and any other {user} becomes "you".</summary>
    public static string Fill(string text, string? user, string me)
    {
        if (!text.Contains('{')) return text;
        text = text.Replace("{me}", me);
        if (!text.Contains("{user}")) return text;
        if (!string.IsNullOrWhiteSpace(user)) return text.Replace("{user}", user.Trim());
        text = Address().Replace(text, "").Replace("{user}", Localizer.T("pet.user.default"));
        return text.Length == 0 ? "" : char.ToUpper(text[0]) + text[1..];
    }

    /// <summary>Calls the user by name first. Nothing changes when the words do so already.</summary>
    public static string Address(string text, string? user)
        => string.IsNullOrWhiteSpace(user) || text.Length == 0 || text.Contains(user.Trim()) ? text : Localizer.Format("pet.user.call", user.Trim(), text);

    [GeneratedRegex(@"[,\uFF0C]\s*\{user\}|\{user\}\s*[,\uFF0C!\uFF01]\s*")] private static partial Regex Address();
}
