using System.Globalization;
using System.Text.RegularExpressions;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.Core.Engine;

/// <summary>Turns the engine's raw result messages into words. Done where a message is shown, not where it arises:
/// a result from another computer then reads in the language of the person looking at it.</summary>
public static partial class WingetErrors
{
    // Meanings: https://github.com/microsoft/winget-cli/blob/master/doc/windows/package-manager/winget/returnCodes.md
    // (the same as `winget error <code>`). Only what an installation can run into; several codes may share a text.
    public static readonly IReadOnlyDictionary<uint, string> Known = new Dictionary<uint, string>
    {
        [0x8A150005] = "cancelled", [0x8A15010C] = "cancelled", [0x8A15006A] = "cancelled",
        [0x8A150006] = "installer", [0x8A150049] = "installer", [0x8A150052] = "installer", [0x8A150108] = "installer", [0x8A150115] = "installer",
        [0x8A150007] = "oldClient",
        [0x8A150008] = "download", [0x8A15002E] = "download", [0x8A150086] = "download", [0x8A15006B] = "download",
        [0x8A15000A] = "sourceBroken", [0x8A15000B] = "sourceBroken", [0x8A15000F] = "source", [0x8A15003F] = "sourceBroken",
        [0x8A150044] = "source", [0x8A150045] = "source", [0x8A15004B] = "source",
        [0x8A150010] = "notForThisPc", [0x8A150113] = "notForThisPc",
        [0x8A150011] = "hash",
        [0x8A150014] = "noPackage",
        [0x8A150017] = "noVersion",
        [0x8A150019] = "needsAdmin",
        [0x8A15002B] = "noUpdate",
        [0x8A15002D] = "security", [0x8A150060] = "security",
        [0x8A15003A] = "policy", [0x8A15001B] = "policy", [0x8A15001C] = "policy", [0x8A15010F] = "policy",
        [0x8A150056] = "notAsAdmin", [0x8A15007D] = "notAsAdmin",
        [0x8A15005F] = "needsLocation",
        [0x8A150061] = "present", [0x8A15010D] = "otherVersion",
        [0x8A15010E] = "newerVersion", [0x8A15004F] = "newerVersion",
        [0x8A15006D] = "service", [0x8A150102] = "busy",
        [0x8A150101] = "inUse", [0x8A150103] = "inUse", [0x8A150111] = "inUse",
        [0x8A150104] = "dependency", [0x8A150110] = "dependency", [0x8A15004C] = "dependency",
        [0x8A150105] = "disk",
        [0x8A150106] = "memory",
        [0x8A150107] = "network",
        // Windows' own codes: no such host, no connection, no answer in time, connection lost.
        [0x80072EE7] = "offline", [0x80072EFD] = "offline", [0x80072EE2] = "offline", [0x80072EFE] = "offline",
        [0x8A150109] = "restartToFinish", [0x8A15010B] = "restartToFinish",
        [0x8A15010A] = "restartFirst",
        [0x8A15008E] = "technology", [0x8A150114] = "technology",
    };

    /// <summary>winget refused because the program is on this computer already: detection had missed it.</summary>
    public static bool MeansInstalled(int exitCode)
        => Known.GetValueOrDefault(unchecked((uint)exitCode)) is "noUpdate" or "present" or "otherVersion" or "newerVersion";

    public static bool MeansInstalled(string? message)
        => Exit().Match(message ?? "") is { Success: true } exit && int.TryParse(exit.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var code)
           && MeansInstalled(code);

    /// <summary>What an unsuccessful `winget install` amounts to. A program that is there already needs nothing — unless
    /// a certain version was asked for: the one that is there may be another.</summary>
    public static StepOutcome Outcome(int exitCode, string? askedVersion)
    {
        var message = $"winget exit {exitCode}";
        return askedVersion == null && MeansInstalled(exitCode) ? StepOutcome.Skip(message) : StepOutcome.Fail(message);
    }

    /// <summary>The message in words, with winget's code kept behind it for looking it up. Anything else comes back unchanged.</summary>
    public static string Explain(string? message)
    {
        if (string.IsNullOrEmpty(message)) return "";
        if (Dependency().Match(message) is { Success: true } dependency)
            return Localizer.Format("engine.winget.after", dependency.Groups[1].Value);
        if (Exit().Match(message) is not { Success: true } exit
            || !int.TryParse(exit.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var code)) return message;
        var hex = unchecked((uint)code);
        return Localizer.Format("engine.winget.withCode", Localizer.T("engine.winget." + Known.GetValueOrDefault(hex, "unknown")),
            code is < 0 or > 0xFFFF ? $"0x{hex:X8}" : code.ToString(CultureInfo.InvariantCulture));
    }

    // MATCHED: written by WingetInstaller and InstallEngine, also by those of other versions on managed computers.
    [GeneratedRegex(@"\Awinget exit (-?\d+)\z")] private static partial Regex Exit();
    [GeneratedRegex(@"\Adependency failed: (.+)\z")] private static partial Regex Dependency();
}
