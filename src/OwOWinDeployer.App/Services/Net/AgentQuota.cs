using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>Where a quota can be read. The names are stored; do not rename them.</summary>
public enum QuotaProvider { Claude, Codex, DeepSeek, Kimi, KimiGlobal, OpenRouter, Antigravity }

/// <summary>An account the user added. Accounts of the command-line tools have a configuration folder (empty: the
/// default one), the others an API key, encrypted for this Windows user.</summary>
public sealed class QuotaAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public QuotaProvider Provider { get; set; }
    public string Name { get; set; } = "";
    public string ConfigDir { get; set; } = "";
    public string KeyEnc { get; set; } = "";
    /// <summary>What the user calls a full balance; null to go by the last top-up.</summary>
    public decimal? OwnTotal { get; set; }
    /// <summary>Balances seen so far, by currency.</summary>
    public Dictionary<string, SeenBalance> Seen { get; set; } = new();
}

/// <summary><paramref name="Full"/> is the balance right after the last top-up that was noticed.</summary>
public sealed record SeenBalance(decimal Full, decimal Last)
{
    /// <summary>A balance only grows by a top-up, and that starts a new count.</summary>
    public static SeenBalance Next(SeenBalance? before, decimal now) => before == null || now > before.Last ? new(now, now) : before with { Last = now };
}

/// <summary>A limit that fills up and is reset, e.g. "5 hours, 40 % used". <paramref name="UsedPercent"/> is null when
/// the answer did not say.</summary>
/// <param name="Resets">As the service put it.</param>
/// <param name="ResetsAt">Local time, where the answer was exact enough.</param>
public sealed record QuotaWindow(string Label, double? UsedPercent, string Resets, DateTime? ResetsAt = null);

/// <summary>How much is left, as a traffic light. The colours of the levels are the styles <c>QuotaBar</c> and
/// <c>QuotaText</c> in App.xaml.</summary>
public enum QuotaLevel { Unknown, Plenty, Low, Critical }

/// <summary>The only place that says where the levels begin.</summary>
public static class QuotaLevels
{
    /// <summary>More than this percent left is plenty.</summary>
    public const int PlentyAbove = 50;
    /// <summary>Less than this percent left is critical; from here to <see cref="PlentyAbove"/> is low.</summary>
    public const int CriticalBelow = 20;

    /// <summary>Goes by the whole percent that is shown, so that the colour never contradicts the number.
    /// Nothing known is <see cref="QuotaLevel.Unknown"/>, not "used up".</summary>
    public static QuotaLevel Of(double? percentLeft)
        => percentLeft is not { } left || !double.IsFinite(left) ? QuotaLevel.Unknown
         : Math.Round(left, MidpointRounding.AwayFromZero) switch { > PlentyAbove => QuotaLevel.Plenty, < CriticalBelow => QuotaLevel.Critical, _ => QuotaLevel.Low };
}

/// <summary>Money (or credits) left. <paramref name="Total"/> only where the service tells it.</summary>
public sealed record QuotaBalance(string Currency, decimal Left, decimal? Total = null)
{
    public const string Credits = "credits";
    public string Show(decimal amount) => Currency == Credits
        ? Localizer.Format("quota.credits", amount.ToString("0.##", CultureInfo.InvariantCulture))
        : Currency + amount.ToString("0.00", CultureInfo.InvariantCulture);
}

/// <summary>What is known about an account. <paramref name="Problem"/> says why there is nothing;
/// <paramref name="IsTemporary"/> when the account itself is fine, e.g. without a network.</summary>
public sealed record QuotaReport(IReadOnlyList<QuotaWindow> Windows, IReadOnlyList<QuotaBalance> Balances, string Plan = "", string Problem = "", bool IsTemporary = false)
{
    public bool HasData => Windows.Count > 0 || Balances.Count > 0;
    public static QuotaReport Failed(string problem, bool isTemporary = false) => new(Array.Empty<QuotaWindow>(), Array.Empty<QuotaBalance>(), "", problem, isTemporary);
}

/// <summary>Reads how much of an AI subscription or balance is left.
///
/// It never opens, reads or copies the sign-in data of Claude Code, Codex or Antigravity. Their vendors allow only their own programs
/// to use it, so the installed program is asked instead: <c>claude -p /usage</c>, <c>claude auth status</c>, the documented
/// <c>codex app-server</c> and <c>agy usage</c>. The other services have public balance endpoints for the user's own API key.</summary>
public static partial class AgentQuota
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const int CliTimeoutSeconds = 40;

    public static bool UsesCli(QuotaProvider provider) => provider is QuotaProvider.Claude or QuotaProvider.Codex or QuotaProvider.Antigravity;
    /// <summary>Whether a second account can live in a folder of its own. Antigravity has no documented way.</summary>
    public static bool HasFolder(QuotaProvider provider) => provider is QuotaProvider.Claude or QuotaProvider.Codex;
    public static string Command(QuotaProvider provider) => provider switch { QuotaProvider.Claude => "claude", QuotaProvider.Antigravity => "agy", _ => "codex" };
    public static bool IsInstalled(QuotaProvider provider) => UsesCli(provider) && CommandFinder.Find(Command(provider)) != null;

    public static async Task<QuotaReport> ReadAsync(QuotaAccount account, CancellationToken ct = default)
    {
        try
        {
            if (UsesCli(account.Provider))
            {
                if (!IsInstalled(account.Provider)) return QuotaReport.Failed(Localizer.Format("quota.notInstalled", Command(account.Provider)));
                return account.Provider switch
                {
                    QuotaProvider.Claude => await ReadClaudeAsync(account, ct),
                    QuotaProvider.Antigravity => await ReadAntigravityAsync(ct),
                    _ => await ReadCodexAsync(account, ct),
                };
            }
            var (url, parse) = account.Provider switch
            {
                QuotaProvider.DeepSeek => ("https://api.deepseek.com/user/balance", (Func<string, QuotaReport>)ParseDeepSeek),
                QuotaProvider.Kimi => ("https://api.moonshot.cn/v1/users/me/balance", json => ParseKimi(json, "¥")),
                QuotaProvider.KimiGlobal => ("https://api.moonshot.ai/v1/users/me/balance", json => ParseKimi(json, "$")),
                _ => ("https://openrouter.ai/api/v1/credits", ParseOpenRouter),
            };
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Dpapi.Unprotect(account.KeyEnc));
            using var response = await Http.SendAsync(request, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) return QuotaReport.Failed(Localizer.T("quota.badKey"));
            if (!response.IsSuccessStatusCode) return QuotaReport.Failed(Localizer.Format("quota.httpError", (int)response.StatusCode), isTemporary: true);
            return parse(await response.Content.ReadAsStringAsync(ct));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return QuotaReport.Failed(Localizer.T("quota.timeout"), isTemporary: true); }
        catch (HttpRequestException) { return QuotaReport.Failed(Localizer.T("quota.offline"), isTemporary: true); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { return QuotaReport.Failed(Localizer.T("quota.unknownAnswer")); }
    }

    private static Dictionary<string, string>? Environment(QuotaAccount account, string variable)
        => account.ConfigDir.Length == 0 ? null : new() { [variable] = System.Environment.ExpandEnvironmentVariables(account.ConfigDir) };

    // ── Claude Code ──────────────────────────────────────────────────────────
    private static async Task<QuotaReport> ReadClaudeAsync(QuotaAccount account, CancellationToken ct)
    {
        // In a folder of its own, so that no project settings apply.
        var folder = Directory.CreateDirectory(Path.Combine(AppPaths.DataRoot, "quota")).FullName;
        var environment = Environment(account, "CLAUDE_CONFIG_DIR");
        var plan = ReadClaudePlanAsync(folder, environment, ct);
        var result = await Proc.RunAsync("claude", new[] { "-p", "/usage", "--output-format", "json", "--no-session-persistence" }, folder, ct, environment, CliTimeoutSeconds);
        var report = ParseClaude(result.StdOut);
        return report.HasData ? report with { Plan = await plan } : report;
    }

    /// <summary>The usage does not name the plan, but the sign-in status does. Never a reason to show nothing: older versions
    /// do not know the command.</summary>
    private static async Task<string> ReadClaudePlanAsync(string folder, Dictionary<string, string>? environment, CancellationToken ct)
    {
        try { return ParseClaudePlan((await Proc.RunAsync("claude", new[] { "auth", "status", "--json" }, folder, ct, environment, PlanTimeoutSeconds)).StdOut); }
        catch (Exception) { return ""; }
    }
    private const int PlanTimeoutSeconds = 15;

    /// <summary>Takes nothing but the plan: the answer also has the e-mail address and the organization.</summary>
    public static string ParseClaudePlan(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("subscriptionType", out var plan) && plan.ValueKind == JsonValueKind.String ? plan.GetString()! : "";
        }
        catch (JsonException) { return ""; }
    }

    /// <summary>The answer is text for people: a title and "12% used" per limit. Unknown wording is shown as it is.</summary>
    public static QuotaReport ParseClaude(string json)
    {
        using var document = JsonDocument.Parse(json);
        var text = document.RootElement.GetProperty("result").GetString() ?? "";
        if (text.Contains("/login", StringComparison.Ordinal)) return QuotaReport.Failed(Localizer.Format("quota.signIn", "claude"));

        var windows = new List<QuotaWindow>();
        var title = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().Trim('*', '#', '|', '-').Trim();
            if (line.StartsWith("Resets", StringComparison.OrdinalIgnoreCase) && windows.Count > 0 && windows[^1].Resets.Length == 0) { windows[^1] = windows[^1] with { Resets = line[6..].Trim(' ', ':') }; continue; }
            var used = UsedPercent().Match(line);
            if (!used.Success) { if (line.StartsWith("Current", StringComparison.OrdinalIgnoreCase)) title = line.TrimEnd(':'); continue; }
            // Title and number can share a line. The breakdown further down lists percentages of something else.
            var own = CurrentTitle().Match(line);
            if (own.Success) title = own.Value.TrimEnd(':', ' ');
            if (title.Length == 0) continue;
            var resets = ResetsAt().Match(line);
            windows.Add(new QuotaWindow(ClaudeLabel(title), double.Parse(used.Groups[1].Value, CultureInfo.InvariantCulture), resets.Success ? resets.Groups[1].Value.Trim() : ""));
            title = "";
        }
        if (windows.Count > 0) return new(windows.Select(w => w with { ResetsAt = ParseReset(w.Resets, DateTimeOffset.Now) }).ToList(), Array.Empty<QuotaBalance>());
        // Only the cost of this very call: signed in without a subscription, e.g. with an API key.
        if (text.Contains("cost", StringComparison.OrdinalIgnoreCase)) return QuotaReport.Failed(Localizer.T("quota.noSubscription"));
        var first = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return QuotaReport.Failed(first.Length > 0 ? first[..Math.Min(first.Length, 200)] : Localizer.T("quota.unknownAnswer"));
    }

    /// <summary>Reads "Dec 23, 11:40pm (Europe/Berlin)" or "3pm" into local time. Null when there is no time of day in it: a
    /// countdown that is hours off would be worse than none.</summary>
    public static DateTime? ParseReset(string text, DateTimeOffset now)
    {
        var parts = ResetMoment().Match(text.Trim());
        if (!parts.Success || !parts.Groups["hour"].Success) return null;
        var zone = TimeZoneInfo.Local;
        if (parts.Groups["zone"].Success && !TimeZoneInfo.TryFindSystemTimeZoneById(parts.Groups["zone"].Value.Trim(), out zone!)) return null;

        int hour = int.Parse(parts.Groups["hour"].Value), minute = parts.Groups["minute"].Success ? int.Parse(parts.Groups["minute"].Value) : 0;
        var half = parts.Groups["half"].Value.ToLowerInvariant();
        if (half.Length > 0) { if (hour is < 1 or > 12) return null; hour = hour % 12 + (half == "pm" ? 12 : 0); }
        if (hour > 23 || minute > 59) return null;

        var there = TimeZoneInfo.ConvertTime(now, zone);
        DateTime at;
        if (parts.Groups["month"].Success)
        {
            if (!DateTime.TryParseExact($"{parts.Groups["month"].Value[..3]} {parts.Groups["day"].Value} {there.Year}", "MMM d yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return null;
            at = day.AddHours(hour).AddMinutes(minute);
            if (at < there.DateTime.AddDays(-60)) at = at.AddYears(1);   // January, asked in December
        }
        else
        {
            at = there.Date.AddHours(hour).AddMinutes(minute);
            if (at <= there.DateTime) at = at.AddDays(1);
        }
        return zone.IsInvalidTime(at) ? null : TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(at, DateTimeKind.Unspecified), zone, TimeZoneInfo.Local);
    }

    private static string ClaudeLabel(string title)
    {
        if (title.StartsWith("Current session", StringComparison.OrdinalIgnoreCase)) return Localizer.T("quota.session");
        var model = Regex.Match(title, @"\((.+)\)").Groups[1].Value;
        return model.Length == 0 || model == "all models" ? Localizer.T("quota.week") : $"{Localizer.T("quota.week")} · {model.Replace(" only", "")}";
    }

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*% used")] private static partial Regex UsedPercent();
    [GeneratedRegex(@"^Current (?:session|week(?: \([^)]*\))?):?", RegexOptions.IgnoreCase)] private static partial Regex CurrentTitle();
    [GeneratedRegex(@"^(?:(?<month>[A-Za-z]{3,9})\s+(?<day>\d{1,2}))?(?:,?\s*(?:at\s+)?(?<hour>\d{1,2})(?::(?<minute>\d{2}))?\s*(?<half>am|pm)?)?\s*(?:\((?<zone>[^)]+)\))?$", RegexOptions.IgnoreCase)] private static partial Regex ResetMoment();
    [GeneratedRegex(@"resets?:? (.+)$", RegexOptions.IgnoreCase)] private static partial Regex ResetsAt();

    // ── Codex ────────────────────────────────────────────────────────────────
    private static async Task<QuotaReport> ReadCodexAsync(QuotaAccount account, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(CliTimeoutSeconds));
        using var process = new Process { StartInfo = Proc.BuildPsi("codex", new[] { "app-server" }, null, Environment(account, "CODEX_HOME")) };
        process.StartInfo.RedirectStandardInput = true;
        process.Start();
        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        try
        {
            await SendAsync("""{"id":1,"method":"initialize","params":{"clientInfo":{"name":"owo-win-deployer","title":"OwO! Win Deployer","version":"1"}}}""");
            while (await process.StandardOutput.ReadLineAsync(limit.Token) is { } line)
            {
                using var message = JsonDocument.Parse(line);
                if (!message.RootElement.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number) continue;   // a notification
                if (id.GetInt32() == 2) return ParseCodex(line);
                await SendAsync("""{"method":"initialized"}""");
                await SendAsync("""{"id":2,"method":"account/rateLimits/read"}""");
            }
            return QuotaReport.Failed(Localizer.T("quota.unknownAnswer"));
        }
        finally { try { process.Kill(entireProcessTree: true); } catch { /* already gone */ } }

        async Task SendAsync(string json) { await process.StandardInput.WriteLineAsync(json.AsMemory(), limit.Token); await process.StandardInput.FlushAsync(limit.Token); }
    }

    public static QuotaReport ParseCodex(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("error", out var error))
        {
            var message = error.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
            return QuotaReport.Failed(message.Contains("auth", StringComparison.OrdinalIgnoreCase) || message.Contains("log", StringComparison.OrdinalIgnoreCase)
                ? Localizer.Format("quota.signIn", "codex") : message.Length > 0 ? message[..Math.Min(message.Length, 200)] : Localizer.T("quota.unknownAnswer"));
        }
        var limits = document.RootElement.GetProperty("result").GetProperty("rateLimits");
        var windows = new List<QuotaWindow>();
        foreach (var name in new[] { "primary", "secondary" })
            if (limits.TryGetProperty(name, out var window) && window.ValueKind == JsonValueKind.Object)
                windows.Add(new QuotaWindow(Duration(Number(window, "windowDurationMins")), Number(window, "usedPercent"), Moment(Number(window, "resetsAt")), Local(Number(window, "resetsAt"))));

        var balances = new List<QuotaBalance>();
        if (limits.TryGetProperty("credits", out var credits) && credits.ValueKind == JsonValueKind.Object && credits.TryGetProperty("balance", out var balance)
            && decimal.TryParse(balance.ToString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var left))
            balances.Add(new QuotaBalance(QuotaBalance.Credits, left));
        return new(windows, balances, limits.TryGetProperty("planType", out var plan) ? plan.GetString() ?? "" : "");
    }

    // ── Antigravity ──────────────────────────────────────────────────────────
    private static async Task<QuotaReport> ReadAntigravityAsync(CancellationToken ct)
    {
        var folder = Directory.CreateDirectory(Path.Combine(AppPaths.DataRoot, "quota")).FullName;
        var result = await Proc.RunAsync("agy", new[] { "usage", "--output-format", "json" }, folder, ct, timeoutSeconds: CliTimeoutSeconds);
        var report = ParseAntigravity(result.StdOut.Trim() is { Length: > 0 } answer ? answer : result.StdErr);
        return report.HasData ? report with { Plan = await AntigravityPlan.GetAsync(ct) } : report;
    }

    /// <summary>Models share their limits in groups, and each group has one per week and one per 5 hours.</summary>
    public static QuotaReport ParseAntigravity(string text)
    {
        // Without a sign-in, or in a version before "agy usage", the answer is a sentence.
        if (!text.StartsWith('{')) return Said(text);
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        if (!root.TryGetProperty("command", out var command) || !command.TryGetProperty("data", out var data) || !data.TryGetProperty("groups", out var groups))
            return Said(Text(root, "error") is { Length: > 0 } error ? error : Text(root, "response"));

        var windows = new List<QuotaWindow>();
        foreach (var group in groups.EnumerateArray())
            // agy lists the week first; the 5 hours lead here, as with Claude Code and Codex.
            foreach (var bucket in group.GetProperty("buckets").EnumerateArray().OrderBy(b => Text(b, "window") == "5h" ? 0 : 1))
            {
                var time = Text(bucket, "window") switch { "5h" => Localizer.Format("quota.hours", 5), "weekly" => Localizer.T("quota.week"), _ => Text(bucket, "name") };
                var resetsAt = DateTimeOffset.TryParse(Text(bucket, "reset_time"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.LocalDateTime : (DateTime?)null;
                windows.Add(new QuotaWindow($"{GroupWord().Replace(Text(group, "name"), "")} · {time}", Number(bucket, "remaining_fraction") is { } left ? (1 - left) * 100 : null,
                    resetsAt?.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "", resetsAt));
            }
        return windows.Count > 0 ? new(windows, Array.Empty<QuotaBalance>()) : QuotaReport.Failed(Localizer.T("quota.unknownAnswer"));

        static QuotaReport Said(string words)
        {
            var first = words.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
            return QuotaReport.Failed(SignInWords().IsMatch(words) ? Localizer.Format("quota.signIn", "agy") : first.Length > 0 ? first[..Math.Min(first.Length, 200)] : Localizer.T("quota.unknownAnswer"));
        }
    }

    [GeneratedRegex(@"\s+models$", RegexOptions.IgnoreCase)] private static partial Regex GroupWord();
    [GeneratedRegex(@"\b(sign(ed)?|log(ged)?)[ -]?in\b|authenticat", RegexOptions.IgnoreCase)] private static partial Regex SignInWords();

    private static string Text(JsonElement owner, string name) => owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
    private static double? Number(JsonElement owner, string name) => owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    private static string Duration(double? minutes) => minutes switch
    {
        null => Localizer.T("quota.limit"),
        10080 => Localizer.T("quota.week"),
        >= 1440 => Localizer.Format("quota.days", Math.Round(minutes.Value / 1440)),
        _ => Localizer.Format("quota.hours", Math.Round(minutes.Value / 60, 1)),
    };

    private static DateTime? Local(double? unixSeconds) => unixSeconds is { } s ? DateTimeOffset.FromUnixTimeSeconds((long)s).LocalDateTime : null;
    private static string Moment(double? unixSeconds) => Local(unixSeconds)?.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";

    // ── services with an API key ─────────────────────────────────────────────
    public static QuotaReport ParseDeepSeek(string json)
    {
        using var document = JsonDocument.Parse(json);
        var balances = document.RootElement.GetProperty("balance_infos").EnumerateArray()
            .Select(b => new QuotaBalance(b.GetProperty("currency").GetString() == "CNY" ? "¥" : "$", decimal.Parse(b.GetProperty("total_balance").GetString()!, CultureInfo.InvariantCulture))).ToList();
        return new(Array.Empty<QuotaWindow>(), balances);
    }

    public static QuotaReport ParseKimi(string json, string currency)
    {
        using var document = JsonDocument.Parse(json);
        return new(Array.Empty<QuotaWindow>(), new[] { new QuotaBalance(currency, document.RootElement.GetProperty("data").GetProperty("available_balance").GetDecimal()) });
    }

    public static QuotaReport ParseOpenRouter(string json)
    {
        using var document = JsonDocument.Parse(json);
        var data = document.RootElement.GetProperty("data");
        return new(Array.Empty<QuotaWindow>(), new[] { new QuotaBalance("$", data.GetProperty("total_credits").GetDecimal() - data.GetProperty("total_usage").GetDecimal(), data.GetProperty("total_credits").GetDecimal()) });
    }
}

/// <summary>The added accounts, in quota.json. Keys are encrypted with DPAPI and never logged.</summary>
public static class QuotaStore
{
    private static readonly string FilePath = Path.Combine(AppPaths.DataRoot, "quota.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static List<QuotaAccount> Load()
    {
        return DataFile.Read<List<QuotaAccount>>(FilePath, Options) ?? new();
    }

    public static void Save(IEnumerable<QuotaAccount> accounts)
    {
        if (!DataFile.Write(FilePath, accounts, Options)) throw new IOException(FilePath);
    }

    public static string Encrypt(string key) => Dpapi.Protect(key.Trim());
}
