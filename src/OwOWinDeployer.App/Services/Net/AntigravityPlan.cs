using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Terminal;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>The name of the Antigravity subscription. <c>agy usage</c> does not tell it; the only documented place is
/// <c>plan_tier</c> in what agy hands to a status line command. So agy is opened once in a terminal nobody sees, with
/// <c>--settings</c>, which counts for that session only: the user's own settings stay as they are, nothing is typed and no
/// conversation begins. The command keeps the plan and drops the rest, which includes the e-mail address.</summary>
public static class AntigravityPlan
{
    // A plan hardly ever changes, and each look opens a program: not with every refresh.
    private static readonly TimeSpan Keep = TimeSpan.FromHours(12), RetryAfter = TimeSpan.FromHours(1);
    private const int LimitSeconds = 20;
    private const string Answer = "plan.txt";

    private static readonly SemaphoreSlim One = new(1);
    private static (string Plan, DateTime At)? _last;

    /// <summary>Empty when it could not be found out; never a reason to show no quota.</summary>
    public static async Task<string> GetAsync(CancellationToken ct)
    {
        await One.WaitAsync(ct);
        try
        {
            if (_last is { } last && DateTime.UtcNow - last.At < (last.Plan.Length > 0 ? Keep : RetryAfter)) return last.Plan;
            var plan = "";
            try { plan = await ReadAsync(Path.Combine(AppPaths.DataRoot, "quota", "agy"), ct); }
            catch (Exception e) when (e is not OperationCanceledException) { AuditLog.Warn($"AI 额度：读不到 Antigravity 套餐（{e.GetType().Name}）"); }
            // A plan that was known stays: one failed look does not end a subscription.
            _last = (plan.Length > 0 ? plan : _last?.Plan ?? "", DateTime.UtcNow);
            return _last.Value.Plan;
        }
        finally { One.Release(); }
    }

    internal static async Task<string> ReadAsync(string folder, CancellationToken ct)
    {
        // A pseudo console starts programs, not the .cmd shims of a package manager.
        if (!PtySession.IsSupported || CommandFinder.Find("agy") is not { } agy || !agy.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return "";
        Directory.CreateDirectory(folder);
        var answer = Path.Combine(folder, Answer);
        File.Delete(answer);
        // agy runs the command in the session's folder, so plain names do and no path needs quoting.
        File.WriteAllText(Path.Combine(folder, "plan.ps1"), Script, new UTF8Encoding(true));
        File.WriteAllText(Path.Combine(folder, "session.json"), Settings);

        using var session = new PtySession();
        session.Start($"\"{agy}\" --settings session.json", folder, 100, 30);
        try
        {
            for (var time = Stopwatch.StartNew(); time.Elapsed.TotalSeconds < LimitSeconds && !session.HasExited;)
            {
                await Task.Delay(250, ct);
                // The first call can come before the sign-in is through and then has no plan yet.
                if (ReadAnswer(answer) is { Length: > 0 } plan) return plan;
            }
            return "";
        }
        finally { try { File.Delete(answer); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* next time */ } }
    }

    private static string ReadAnswer(string file)
    {
        try { return File.Exists(file) ? Clean(File.ReadAllText(file)) : ""; }
        catch (IOException) { return ""; }   // being written
    }

    /// <summary>One short line, whatever came.</summary>
    internal static string Clean(string text)
    {
        var line = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return line[..Math.Min(line.Length, 40)];
    }

    internal static readonly string Settings = JsonSerializer.Serialize(new { statusLine = new { type = "command", command = "powershell -NoProfile -ExecutionPolicy Bypass -File plan.ps1" } });

    internal const string Script = """
        $plan = ([Console]::In.ReadToEnd() | ConvertFrom-Json).plan_tier
        if ($plan) { [IO.File]::WriteAllText((Join-Path $PSScriptRoot 'plan.txt'), [string]$plan) }
        """;
}
