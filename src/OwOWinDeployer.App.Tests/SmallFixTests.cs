using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.App.ViewModels.Net;
using OwOWinDeployer.App.ViewModels.Tools;
using OwOWinDeployer.Core.I18n;
using Xunit;

namespace OwOWinDeployer.App.Tests;

[Collection("Language")]
public class SmallFixTests
{
    [Theory]
    [InlineData("80，443")]
    [InlineData("80; 443")]
    [InlineData("80；443")]
    [InlineData("80 443")]
    [InlineData(" 80 、443 ")]
    public void Ports_AcceptOtherSeparators(string text)
    {
        Assert.Null(NetInputRules.ValidatePortList(text));
        Assert.Equal(new[] { 80, 443 }, NetInputRules.ParsePortList(text));
    }

    [Fact]
    public void Ports_KeepSpacesAroundARange()
        => Assert.Equal(new[] { 80, 81, 82 }, NetInputRules.ParsePortList("80 - 82"));

    [Theory]
    [InlineData("%zz")]
    [InlineData("100%")]
    [InlineData("%E4%B8")]
    public void UrlDecode_ThatFails_IsNotASuccess(string text)
    {
        var tool = new UrlToolViewModel { InputText = text };
        tool.DecodeCommand.Execute(null);
        Assert.True(tool.IsError);
        Assert.Equal("", tool.OutputText);
    }

    [Fact]
    public void UrlDecode_StillDecodes()
    {
        var tool = new UrlToolViewModel { InputText = "a%20%E4%B8%AD+b" };
        tool.DecodeCommand.Execute(null);
        Assert.False(tool.IsError);
        Assert.Equal("a 中+b", tool.OutputText);
    }

    [Fact]
    public void Hosts_SwitchingAGroupOff_ChangesTheSummary()
    {
        var dir = Path.Combine(Path.GetTempPath(), "owo-hosts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "hosts");
            File.WriteAllText(path, "127.0.0.1 a.test\r\n127.0.0.1 b.test\r\n");
            var page = new HostsViewModel(path, Path.Combine(dir, "backups"));
            var changed = new List<string?>();
            page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            page.Groups[0].ToggleCommand.Execute(null);

            Assert.Contains(nameof(HostsViewModel.Summary), changed);
            Assert.Equal(Localizer.Format("hosts.summary", 1, 2, 0), page.Summary);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("{\n  \"a\": 1,\n}", 3, 1, "trailingComma")]
    [InlineData("{\"名\": 'x'}", 1, 7, "singleQuote")]
    [InlineData("{\"a\": 1 \"b\": 2}", 1, 9, "missingComma")]
    [InlineData("{a: 1}", 1, 2, "bareName")]
    [InlineData("{\"a\": 1", 1, 8, "unfinished")]
    public void Json_SaysWhereAndWhatIsWrong(string text, int line, int column, string cause)
    {
        var tool = new JsonToolViewModel { InputText = text };
        tool.FormatCommand.Execute(null);
        Assert.True(tool.IsError);
        Assert.Equal(Localizer.Format("strtools.status.error",
            Localizer.Format("strtools.json.at", line, column, Localizer.T("strtools.json." + cause))), tool.Status);
    }

    [Fact]
    public void Hosts_TheFlushDoesNotHideTheWrite()
    {
        Assert.Equal("hosts.status.writtenFlushed", HostsViewModel.FlushStatusKey(ok: true, afterWrite: true));
        Assert.Equal("hosts.status.writtenFlushFailed", HostsViewModel.FlushStatusKey(ok: false, afterWrite: true));
        Assert.Equal("hosts.status.flushed", HostsViewModel.FlushStatusKey(ok: true, afterWrite: false));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.0.5", true)]
    [InlineData("192.168.0.6", false)]
    public void Clipboard_KnowsItsOwnAddress(string ip, bool own)
        => Assert.Equal(own, ViewModels.Link.MyDevicesViewModel.IsThisComputer(ip, ["192.168.0.5"]));

    [Fact]
    public void Cloudflare_AMalformedToken_IsNotToldToSwitchTheMode()
    {
        const string error = "Invalid request headers (#6003)";
        var malformed = ViewModels.Net.CloudflareDdnsViewModel.InvalidHint(error, "abc!!", globalKey: false);
        Assert.EndsWith(Localizer.T("cloud.token.invalidHintFormat"), malformed);
        var otherKind = ViewModels.Net.CloudflareDdnsViewModel.InvalidHint(error, new string('a', 37), globalKey: false);
        Assert.EndsWith(Localizer.T("cloud.token.invalidHint6003"), otherKind);
    }

    [Fact]
    public void EverydayUse_ReadsPlainWordsForTheInstallMethod()
    {
        Assert.Equal(Localizer.T("install.method.auto"), ViewModels.AppItemViewModel.MethodText("winget", Services.Infra.UsageLevel.Basic));
        Assert.Equal(Localizer.T("install.method.manual"), ViewModels.AppItemViewModel.MethodText("manual", Services.Infra.UsageLevel.Basic));
        Assert.Equal("winget", ViewModels.AppItemViewModel.MethodText("winget", Services.Infra.UsageLevel.Full));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ARuntime_HasNoStart(bool noLaunch, bool start)
    {
        Sta.Run(() =>
        {
            var item = new ViewModels.AppItemViewModel(new Core.Models.CatalogItem { Id = "x", Name = "x", NoLaunch = noLaunch }) { Installed = true };
            Assert.Equal(start, item.ShowLaunch);
        });
    }

    [Theory]
    [InlineData(@"C:\a\b.txt", 30, @"C:\a\b.txt")]
    [InlineData(@"C:\Users\someone\Documents\list.csv", 18, @"C:\Users…\list.csv")]
    [InlineData(@"C:\a\a-very-long-file-name.csv", 9, "…name.csv")]
    public void Paths_AreShortenedInTheMiddle(string path, int room, string shown)
        => Assert.Equal(shown, Behaviors.PathTextBlock.Shorten(path, s => s.Length <= room));

    [Fact]
    public void DiskHealth_IsTranslated()
    {
        Assert.Equal(Localizer.T("sysov.disk.healthy"), ViewModels.Sys.DiskHealth.Text("Healthy"));
        Assert.Equal(Localizer.T("common.unknown"), ViewModels.Sys.DiskHealth.Text(null));
    }

    [Fact]
    public void PinnedEntries_DoNotScrollWithTheirGroup()
    {
        var group = new ViewModels.NavGroupViewModel("", "nav.group.misc");
        group.Items.Add(new ViewModels.NavItemViewModel("", "nav.logs", this));
        group.Items.Add(new ViewModels.NavItemViewModel("", "nav.settings", this) { IsPinned = true });
        Assert.Equal(group.Items[0], Assert.Single(group.ScrollingItems));
    }

    /// <summary>A focusable list or page host gets the focus frame around everything in it after a search jump.</summary>
    [Theory]
    [InlineData("MainWindow.xaml", "x:Name=\"Page\" Focusable=\"False\"")]
    [InlineData("Views/Ftp/FtpView.xaml", "Content=\"{Binding Current}\" Focusable=\"False\"")]
    [InlineData("Views/Clip/ClipSyncView.xaml", "Content=\"{Binding Current}\" Focusable=\"False\"")]
    [InlineData("App.xaml", "<Style TargetType=\"ItemsControl\">")]
    public void PageContainers_TakeNoFocus(string file, string mark)
        => Assert.Contains(mark, File.ReadAllText(Path.Combine(SourceTree.App, file)));
}
