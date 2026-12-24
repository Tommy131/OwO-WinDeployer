using System.Text.RegularExpressions;

namespace OwOWinDeployer.Core.Backup;

/// <summary>What is never backed up, and what the user should be warned about before backing up.</summary>
public static partial class Protected
{
    [GeneratedRegex(@"^(\.credentials.*|auth.*\.(json|lock).*|.*oauth.*|google_accounts.*|cap_sid|\.claude\.json.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex AgentLoginName();

    [GeneratedRegex(@"^(id_[^.]+|.*\.(pem|key|pfx|p12|ppk|kdbx)|\.env(\..*)?|.*credential.*|.*token.*|\.netrc)$", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();

    private static readonly string[] AgentDirs = { ".claude", ".codex", ".gemini", ".agents" };

    /// <summary>The login of a coding agent. Those products do not allow other software to copy it, so it is left
    /// out whatever the user picked.</summary>
    public static bool IsAgentLogin(string path)
    {
        var parts = path.Replace('/', '\\').Split('\\');
        var name = parts[^1];
        if (name.StartsWith(".claude.json", StringComparison.OrdinalIgnoreCase)) return true;
        if (!parts.Any(p => AgentDirs.Contains(p, StringComparer.OrdinalIgnoreCase))) return false;
        return AgentLoginName().IsMatch(name) || parts.Contains(".sandbox-secrets", StringComparer.OrdinalIgnoreCase);
    }

    public static bool LooksSecret(string path) => SecretName().IsMatch(Path.GetFileName(path));
}
