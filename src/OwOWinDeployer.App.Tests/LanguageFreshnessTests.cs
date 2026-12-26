using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.App.ViewModels.Deploy;
using OwOWinDeployer.App.ViewModels.Ftp;
using OwOWinDeployer.App.ViewModels.Launch;
using OwOWinDeployer.App.ViewModels.Net;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.App.ViewModels.Sys;
using OwOWinDeployer.App.ViewModels.Tools;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Models;
using OwOWinDeployer.Core.Engine;
using OwOWinDeployer.Core;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>A page that was open while the language was switched has to read like one opened afterwards. Each view model
/// that can be built without doing anything to the machine is built in one language, taken through the others, and then
/// compared text by text with a new one.</summary>
[Collection("Language")]
public class LanguageFreshnessTests
{
    private static readonly ServerInfo Server = new() { Id = "nginx", Name = "nginx", Dir = Path.Combine(Path.GetTempPath(), "owo-no-server") };

    private static readonly Dictionary<string, Func<object>> Pages = new()
    {
        ["Maintenance"] = () => new MaintenanceViewModel(),
        ["Progress"] = () => new ProgressViewModel(),
        ["Power"] = () => new PowerViewModel(),
        ["DiskClean"] = () => new DiskCleanViewModel(),
        ["Startup"] = () => new StartupViewModel(),
        ["ProcessManager"] = () => new ProcessManagerViewModel(),
        ["SystemOverview"] = () => new SystemOverviewViewModel(),
        ["EnvVars"] = () => new EnvVarsViewModel(),
        ["Tweaks"] = () => new TweaksViewModel(),
        ["Wsl"] = () => new WslViewModel(),
        ["UsbIp"] = () => new UsbIpGuideViewModel(),
        ["AdvancedTools"] = () => new AdvancedToolsViewModel(),
        ["Gnome"] = () => new GnomeRemoteDesktopViewModel(),
        ["SshTools"] = () => new SshToolsViewModel(),
        ["StringTools"] = () => new StringToolsViewModel(),
        ["TypingTest"] = () => new TypingTestViewModel(),
        ["NetworkTools"] = () => new NetworkToolsViewModel(),
        ["Cloudflare"] = () => new CloudflareDdnsViewModel(),
        ["Hosts"] = () => new HostsViewModel(Path.Combine(Path.GetTempPath(), "owo-no-hosts"), Path.Combine(Path.GetTempPath(), "owo-no-backups")),
        ["ServerList"] = () => new ServerListViewModel(new Catalog(), new PathResolver(new Dictionary<string, string>()), _ => { }),
        ["ServerDetail"] = () => new ServerDetailViewModel(Server, () => { }),
        ["Launch"] = () => new LaunchCenterViewModel(),
        ["Log"] = () => new LogViewModel(),
        ["Settings"] = () => new SettingsViewModel(),
        ["FtpConfig"] = () => new FtpConfigViewModel(),
        ["FtpClient"] = () => new FtpClientViewModel(),
    };

    /// <summary>Not the language of the interface: the typing test has its own, chosen on the page.</summary>
    private static readonly Regex OwnLanguage = new(@"^TypingTest\.(UnitText|Pieces)", RegexOptions.Compiled);

    public static TheoryData<string> Names => new(Pages.Keys);

    [Theory, MemberData(nameof(Names))]
    public void NothingKeeps_TheTextOfThePreviousLanguage(string page)
    {
        var before = Localizer.Current;
        try
        {
            Localizer.SetLanguage(Lang.Zh);
            var switched = Pages[page]();
            Read(switched);   // texts that are cached on first use are cached in Chinese now
            Localizer.SetLanguage(Lang.En);
            Read(switched);
            Localizer.SetLanguage(Lang.De);
            var fresh = Read(Pages[page]());
            var stale = Read(switched).Where(t => fresh.TryGetValue(t.Key, out var now) && now != "" && now != t.Value && !OwnLanguage.IsMatch(page + "." + t.Key))
                .Select(t => $"{t.Key}: \"{t.Value}\" instead of \"{fresh[t.Key]}\"").ToList();
            Assert.True(stale.Count == 0, page + " keeps old text:\n" + string.Join("\n", stale));
        }
        finally { Localizer.SetLanguage(before); }
    }

    // Every text property of the page, and of the rows and child pages it holds.
    private static Dictionary<string, string> Read(object page)
    {
        var texts = new Dictionary<string, string>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Walk(page, "", 0);
        return texts;

        void Walk(object item, string path, int depth)
        {
            if (depth > 3 || !seen.Add(item)) return;
            foreach (var property in item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetIndexParameters().Length > 0) continue;
                object? value;
                try { value = property.GetValue(item); }
                catch (TargetInvocationException) { continue; }
                var name = path + property.Name;
                if (value is string text) texts[name] = text;
                else if (value is IEnumerable list)
                {
                    var i = 0;
                    foreach (var row in list)
                    {
                        if (row is string s) texts[$"{name}[{i}]"] = s;
                        else if (row != null && Ours(row)) Walk(row, $"{name}[{i}].", depth + 1);
                        i++;
                    }
                }
                else if (value != null && Ours(value)) Walk(value, name + ".", depth + 1);
            }
        }
        static bool Ours(object o) => o.GetType().Namespace?.StartsWith("OwOWinDeployer") == true && !o.GetType().IsEnum;
    }
}
