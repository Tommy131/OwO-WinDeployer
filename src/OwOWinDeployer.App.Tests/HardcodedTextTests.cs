using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>No Chinese written into the code reaches the user: every literal of App and Core, and every XAML, is read.
/// What may stay is listed here with the reason. Left out as a whole: comments, the arguments of audit-log calls
/// (that log is Chinese on purpose) and literals that a "MATCHED:" comment marks as the output of another program.</summary>
public class HardcodedTextTests
{
    // Han characters and the full-width punctuation that only Chinese text uses.
    private static readonly Regex Chinese = new(@"[\u3400-\u9fff\u3000-\u303f\uff00-\uffef]", RegexOptions.Compiled);
    private static readonly Regex AuditCall = new(@"(AuditLog\.\w+|\bAudit\??\.Invoke)\s*$", RegexOptions.Compiled);

    /// <summary>(file, text the literal contains, why it stays). "*" covers the whole file.</summary>
    private static readonly (string File, string Text, string Why)[] Allowed =
    {
        ("App/Services/Infra/AuditLog.cs", "应用", "level names inside the audit log"),
        ("App/Services/Infra/AuditLog.cs", "操作", "level names inside the audit log"),
        ("App/Services/Infra/AuditLog.cs", "警告", "level names inside the audit log"),
        ("App/Services/Infra/AuditLog.cs", "错误", "level names inside the audit log"),
        ("App/Services/Link/Input/InputState.cs", "*", "why sharing ended, for the audit log"),
        ("App/Services/Link/Input/InputShare.cs", "Windows 没有接受输入", "why sharing ended, for the audit log"),
        ("App/Services/Link/Input/InputShare.cs", "正在设置快捷键", "why sharing ended, for the audit log"),
        ("App/Services/Link/Input/InputShare.cs", "按着键时漏掉了键盘或鼠标的输入", "why sharing ended, for the audit log"),
        ("App/Services/Link/Input/InputShare.cs", "中间漏收了数据", "why sharing ended, for the audit log"),
        ("App/Services/Link/Input/InputShare.cs", "电脑锁屏或睡眠", "why sharing ended, for the audit log"),
        ("App/Services/Link/Input/InputShare.cs", "当前窗口不接受输入", "why sharing ended, for the audit log"),
        ("App/Services/Link/Input/WindowsInput.cs", "不能监听键盘和鼠标", "why sharing ended, for the audit log"),
        ("App/Services/Sys/TypingSpeed.cs", "*", "the sentences of the Chinese typing test"),
        ("App/Behaviors/InputFilter.cs", "0-9", "accepts the Chinese comma and semicolon as input"),
        ("App/ViewModels/MainViewModel.cs", "*search", "search words, so that each language finds a page"),
        ("App/ViewModels/Shell/SearchWords.cs", "*", "search words, so that each language finds a page"),
        ("App/ViewModels/Sys/EnvVarsViewModel.cs", "，", "composes the audit entry"),
        ("App/ViewModels/Sys/EnvVarsViewModel.cs", "新增", "composes the audit entry"),
        ("App/ViewModels/Sys/EnvVarsViewModel.cs", "删除", "composes the audit entry"),
        ("App/ViewModels/Sys/EnvVarsViewModel.cs", "修改", "composes the audit entry"),
        ("App/ViewModels/Sys/DiskCleanViewModel.cs", "缓存清理", "name of the run in the audit log"),
        ("App/ViewModels/Sys/DiskCleanViewModel.cs", "项目产物清理", "name of the run in the audit log"),
        ("App/ViewModels/Deploy/ProgressViewModel.cs", "成功", "status code stored in the run history"),
        ("App/ViewModels/Deploy/ProgressViewModel.cs", "失败", "status code stored in the run history"),
        ("App/ViewModels/Deploy/ProgressViewModel.cs", "已取消", "status code stored in the run history"),
        ("App/ViewModels/Deploy/ProgressViewModel.cs", "已中断", "status code stored in the run history"),
        ("App/ViewModels/Deploy/ProgressViewModel.cs", "跳过", "status code stored in the run history"),
        ("App/Views/Common/WelcomeDialog.cs", "中文", "a language is named in its own words"),
        ("App/Views/Tools/TypingTestView.xaml", "中文", "a language is named in its own words"),
        ("Core/I18n/Lang.cs", "中文", "a language is named in its own words"),
        ("App/ViewModels/MainViewModel.cs", "成功", "result word inside audit entries"),
        ("App/ViewModels/MainViewModel.cs", "失败", "result word inside audit entries"),
        ("App/ViewModels/MainViewModel.cs", "跳过", "result word inside audit entries"),
        ("App/ViewModels/Net/ServiceConfigViewModel.cs", "启动", "verb inside the audit entry"),
        ("App/ViewModels/Net/ServiceConfigViewModel.cs", "停止", "verb inside the audit entry"),
        ("App/ViewModels/Net/ServiceConfigViewModel.cs", "重载", "verb inside the audit entry"),
        ("App/ViewModels/Net/ServiceConfigViewModel.cs", "重启", "verb inside the audit entry"),
        ("App/ViewModels/Ftp/FtpConfigViewModel.cs", "新增用户", "audit entry, written by Persist"),
        ("App/ViewModels/Ftp/FtpConfigViewModel.cs", "编辑用户", "audit entry, written by Persist"),
        ("App/ViewModels/Ftp/FtpConfigViewModel.cs", "删除用户", "audit entry, written by Persist"),
        ("App/ViewModels/Ftp/FtpConfigViewModel.cs", "新增分组", "audit entry, written by Persist"),
        ("App/ViewModels/Ftp/FtpConfigViewModel.cs", "编辑分组", "audit entry, written by Persist"),
        ("App/ViewModels/Ftp/FtpConfigViewModel.cs", "删除分组", "audit entry, written by Persist"),
        ("App/ViewModels/Deploy/BackupViewModel.cs", "，", "accepts the Chinese comma as input"),
        ("App/ViewModels/Shell/SettingsViewModel.cs", "，", "accepts the Chinese comma as input"),
        ("App/Views/Server/VhostDialog.cs", "，", "accepts the Chinese comma as input"),
        ("App/ViewModels/Shell/SettingsViewModel.cs", "；", "accepts the Chinese semicolon as input"),
        ("App/Views/Server/VhostDialog.cs", "；", "accepts the Chinese semicolon as input"),
    };

    [Fact]
    public void NoHardcodedChinese_ReachesTheUser()
    {
        var found = new List<string>();
        var used = new HashSet<(string, string)>();
        foreach (var (name, root) in new[] { ("App", SourceTree.App), ("Core", SourceTree.Core) })
            foreach (var file in SourceTree.Files(root, "*.cs").Concat(SourceTree.Files(root, "*.xaml")))
            {
                var path = name + "/" + Path.GetRelativePath(root, file).Replace('\\', '/');
                var source = File.ReadAllText(file);
                var literals = file.EndsWith(".cs") ? CSharpText.Literals(source) : XamlText(source);
                var lines = source.Split('\n');
                foreach (var (line, text, call) in literals)
                {
                    if (!Chinese.IsMatch(text) || AuditCall.IsMatch(call)) continue;
                    if (Enumerable.Range(Math.Max(0, line - 10), Math.Min(10, line)).Any(i => lines[i].Contains("MATCHED:"))) continue;
                    var reason = Allowed.FirstOrDefault(a => a.File == path && (a.Text == "*" || text.Contains(a.Text)
                        || a.Text == "*search" && IsSearchWords(lines, line)));
                    if (reason.File != null) { used.Add((reason.File, reason.Text)); continue; }
                    found.Add($"{path}:{line}: {text}");
                }
            }
        Assert.True(found.Count == 0, "Chinese text in code; move it to I18n/Resources:\n" + string.Join("\n", found));
        Assert.Empty(Allowed.Where(a => !used.Contains((a.File, a.Text))).Select(a => a.File + " " + a.Text));
    }

    // The keyword tables and the search entries built from literals.
    private static bool IsSearchWords(string[] lines, int line)
    {
        for (var i = line - 1; i >= 0 && i > line - 40; i--)
            if (lines[i].Contains("SearchKeywords") || lines[i].Contains("Keywords =")) return true;
        return false;
    }

    private static IEnumerable<(int Line, string Text, string Call)> XamlText(string source)
    {
        var bare = Regex.Replace(source, "<!--.*?-->", m => new string('\n', m.Value.Count(c => c == '\n')), RegexOptions.Singleline);
        return bare.Split('\n').Select((text, i) => (i + 1, text.Trim(), ""));
    }

    [Fact]
    public void TheReader_SeesEveryKindOfString_AndNoComments()
    {
        const string code = """"
            // 注释
            /* 注释 */
            var a = "甲\"乙"; var b = @"丙""丁"; var c = $"戊{x:0}{(y ? "己" : "{")}庚{{";
            var d = $@"辛{z}"; var e = '壬'; var f = """
                癸
                """; var g = "http://example"; AuditLog.Action($"子{string.Join("丑", list)}");
            """";
        var read = CSharpText.Literals(code).ToList();
        foreach (var expected in "甲丙戊己庚辛壬癸子丑") Assert.Contains(read, r => r.Text.Contains(expected));
        Assert.DoesNotContain(read, r => r.Text.Contains("注释"));
        Assert.All(read.Where(r => r.Text.Contains('子') || r.Text.Contains('丑')), r => Assert.Matches(AuditCall, r.Call));
        Assert.DoesNotMatch(AuditCall, read.First(r => r.Text.Contains('甲')).Call);
    }
}

/// <summary>The string and character literals of a C# source, each with the audit call it is an argument of, if any.</summary>
internal static class CSharpText
{
    private static readonly Regex Char = new(@"\G'(\\[^']+|[^'\\])'", RegexOptions.Compiled);
    private static readonly Regex Prefix = new(@"\G[$@]*(?="")", RegexOptions.Compiled);
    private static readonly Regex Audit = new(@"(AuditLog\.\w+|\bAudit\??\.Invoke)\s*$", RegexOptions.Compiled);

    public static List<(int Line, string Text, string Call)> Literals(string source)
    {
        var found = new List<(int, string, string)>();
        var line = 1;
        Code(0, hole: false, "");
        return found;

        // Reads code from i; inside an interpolation hole it stops after the closing brace.
        int Code(int i, bool hole, string call)
        {
            var calls = new Stack<string>();
            var depth = 0;
            while (i < source.Length)
            {
                var c = source[i];
                if (c == '\n') { line++; i++; continue; }
                if (c == '/' && i + 1 < source.Length && source[i + 1] == '/') { while (i < source.Length && source[i] != '\n') i++; continue; }
                if (c == '/' && i + 1 < source.Length && source[i + 1] == '*')
                {
                    var end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    end = end < 0 ? source.Length : end + 2;
                    line += source.AsSpan(i, end - i).Count('\n');
                    i = end;
                    continue;
                }
                if (c == '\'' && Char.Match(source, i) is { Success: true } one) { found.Add((line, one.Value, call)); i += one.Length; continue; }
                if (c is '"' or '$' or '@' && Prefix.Match(source, i) is { Success: true } prefix) { i = Text(i + prefix.Length, prefix.Value, call); continue; }
                if (c == '(')
                {
                    calls.Push(call);
                    var head = source[Math.Max(0, i - 40)..i];
                    if (Audit.Match(head) is { Success: true } audit) call = audit.Value.Trim();
                }
                else if (c == ')' && calls.Count > 0) call = calls.Pop();
                else if (c == '{') depth++;
                else if (c == '}')
                {
                    if (hole && depth == 0) return i + 1;
                    depth--;
                }
                i++;
            }
            return i;
        }

        int Text(int i, string prefix, string call)
        {
            var start = line;
            var quotes = 0;
            while (i + quotes < source.Length && source[i + quotes] == '"') quotes++;
            if (quotes >= 3)   // raw string: taken as it is, holes included
            {
                var end = source.IndexOf(new string('"', quotes), i + quotes, StringComparison.Ordinal);
                var body = source[(i + quotes)..end];
                line += body.Count(x => x == '\n');
                found.Add((start, body, call));
                return end + quotes;
            }
            bool interpolated = prefix.Contains('$'), verbatim = prefix.Contains('@');
            var text = new StringBuilder();
            for (i++; i < source.Length;)
            {
                var c = source[i];
                var next = i + 1 < source.Length ? source[i + 1] : '\0';
                if (interpolated && c is '{' or '}' && next == c) { text.Append(c); i += 2; continue; }
                if (interpolated && c == '{') { i = Code(i + 1, hole: true, call); text.Append("{}"); continue; }
                if (c == '"')
                {
                    if (verbatim && next == '"') { text.Append('"'); i += 2; continue; }
                    i++;
                    break;
                }
                if (c == '\\' && !verbatim) { text.Append(c).Append(next); i += 2; continue; }
                if (c == '\n') line++;
                text.Append(c);
                i++;
            }
            found.Add((start, text.ToString(), call));
            return i;
        }
    }
}
