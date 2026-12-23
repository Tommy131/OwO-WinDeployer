using OwOWinDeployer.Core.Net;
using Xunit;

namespace OwOWinDeployer.Core.Tests;

/// <summary>Hosts file parsing and rendering (FR: local hosts manager). No disk, no UI.</summary>
public class HostsTextTests
{
    private const string Imported = "Imported";

    private static HostsDocument Doc(params HostsGroup[] groups)
    {
        var doc = new HostsDocument();
        foreach (var g in groups) doc.Groups.Add(g);
        return doc;
    }

    private static HostsGroup Group(string name, bool enabled, params HostsEntry[] entries)
    {
        var g = new HostsGroup { Name = name, Enabled = enabled };
        foreach (var e in entries) g.Entries.Add(e);
        return g;
    }

    private static HostsEntry Map(string address, string host, string note = "", bool enabled = true)
        => new() { Address = address, Host = host, Note = note, Enabled = enabled };

    [Fact]
    public void RoundTrip_KeepsGroupsSwitchesAndSurroundingLines()
    {
        var doc = Doc(
            Group("本机", true, Map("127.0.0.1", "app.local", "开发环境"), Map("127.0.0.1", "old.local", enabled: false)),
            Group("屏蔽", false, Map("0.0.0.0", "ads.example")));
        doc.Prefix = "# Copyright (c) Microsoft\n127.0.0.1 localhost";
        doc.Suffix = "# kept after the block";
        doc.ForeignLines.Add("# a hand-written note");

        var text = HostsText.Render(doc);
        var again = HostsText.Render(HostsText.Parse(text, Imported));

        Assert.Equal(text, again);
        var parsed = HostsText.Parse(text, Imported);
        Assert.Equal("本机", parsed.Groups[0].Name);
        Assert.False(parsed.Groups[0].Entries[1].Enabled);
        Assert.False(parsed.Groups[1].Enabled);
        Assert.True(parsed.Groups[1].Entries[0].Enabled);
        Assert.Contains("localhost", parsed.Prefix);
        Assert.Contains("kept after", parsed.Suffix);
        Assert.Contains("# a hand-written note", parsed.ForeignLines);
    }

    [Fact]
    public void Render_DisabledGroup_CommentsEveryLine_ButKeepsEachEntrysOwnSwitch()
    {
        var doc = Doc(Group("屏蔽", false, Map("0.0.0.0", "ads.example"), Map("0.0.0.0", "track.example", enabled: false)));

        var text = HostsText.Render(doc);

        Assert.Contains("# grp | 0.0.0.0 ads.example", text);
        Assert.Contains("# off | 0.0.0.0 track.example", text);
        var parsed = HostsText.Parse(text, Imported);
        Assert.False(parsed.Groups[0].Enabled);
        Assert.True(parsed.Groups[0].Entries[0].Enabled);
        Assert.False(parsed.Groups[0].Entries[1].Enabled);
    }

    /// <summary>Text behind a mapping can stop Windows from resolving it, so none is written, and nothing but ASCII either.</summary>
    [Fact]
    public void Render_WritesMappingsOnly_AndPlainAscii()
    {
        var text = HostsText.Render(Doc(Group("本机 😀", true, Map("127.0.0.1", "app.local", "开发环境"))));

        Assert.Contains("\r\n127.0.0.1 app.local\r\n", text);
        Assert.True(System.Text.Ascii.IsValid(text));
        var again = HostsText.Parse(text, Imported);
        Assert.Equal("本机 😀", again.Groups[0].Name);
        Assert.False(again.Outdated);
    }

    [Theory]
    [InlineData("Home", "127.0.0.1 app.local # 开发环境", "开发环境")]
    [InlineData("本机", "127.0.0.1 app.local", "")]
    public void Parse_ReadsBlocksOfEarlierVersions_AndReportsThem(string name, string line, string note)
    {
        var doc = HostsText.Parse($"{HostsText.BeginMarker}\n# group: 22b77e95171849428d77f43b1b9da2db | {name} | on\n{line}\n{HostsText.EndMarker}\n", Imported);

        Assert.True(doc.Outdated);
        Assert.Equal(name, doc.Groups[0].Name);
        Assert.Equal(note, doc.Groups[0].Entries[0].Note);
    }

    [Fact]
    public void Import_LiftsRealMappings_AndLeavesSystemLinesInPlace()
    {
        var stock = string.Join("\n",
            "# Copyright (c) 1993-2009 Microsoft Corp.",
            "# 127.0.0.1 localhost",
            "127.0.0.1 localhost",
            "::1 localhost",
            "10.0.0.8 dev.internal # 内网",
            "192.168.1.5 build.internal ci.internal");

        var doc = HostsText.Parse(stock, Imported);

        Assert.False(doc.Managed);
        Assert.Single(doc.Groups);
        Assert.Equal(Imported, doc.Groups[0].Name);
        Assert.Equal(new[] { "dev.internal", "build.internal", "ci.internal" },
            doc.Groups[0].Entries.Select(e => e.Host).ToArray());
        Assert.Equal("内网", doc.Groups[0].Entries[0].Note);
        Assert.Equal("192.168.1.5", doc.Groups[0].Entries[1].Address);
        Assert.Contains("127.0.0.1 localhost", doc.Prefix);
        Assert.Contains("# 127.0.0.1 localhost", doc.Prefix);
        Assert.DoesNotContain("dev.internal", doc.Prefix);
    }

    [Fact]
    public void RenderTwice_IsStable_ForAnImportedFile()
    {
        var doc = HostsText.Parse("127.0.0.1 localhost\n10.0.0.8 dev.internal\n", Imported);
        Assert.Equal(HostsText.Render(doc), HostsText.Render(HostsText.Parse(HostsText.Render(doc), Imported)));
    }

    [Fact]
    public void GroupName_WithPipesAndSlashes_RoundTrips()
    {
        var doc = Doc(Group(@"广告 | 追踪\列表", true, Map("0.0.0.0", "ads.example")));
        var parsed = HostsText.Parse(HostsText.Render(doc), Imported);
        Assert.Equal(@"广告 | 追踪\列表", parsed.Groups[0].Name);
    }

    [Fact]
    public void Render_StripsLineBreaks_SoANoteCannotInjectAMapping()
    {
        var doc = Doc(Group("g", true, Map("10.0.0.1", "ok.example", "备注\n0.0.0.0 evil.example")));
        var text = HostsText.Render(doc);
        Assert.DoesNotContain("evil.example", text.Split('\n')[2]);
        Assert.Single(HostsText.Parse(text, Imported).Entries);
    }

    [Fact]
    public void Rules_RejectBadAddressHostAndLineBreaks()
    {
        Assert.Contains(HostsRules.CheckEntry("999.0.0.1", "ok", ""), e => e.Issue == HostsIssue.BadAddress);
        Assert.Contains(HostsRules.CheckEntry("127.0.0.1", "*.example", ""), e => e.Issue == HostsIssue.BadHost);
        Assert.Contains(HostsRules.CheckEntry("127.0.0.1", "", ""), e => e.Issue == HostsIssue.Empty);
        Assert.Contains(HostsRules.CheckEntry("::1", "ok", "a\nb"), e => e.Issue == HostsIssue.Newline);
        Assert.Empty(HostsRules.CheckEntry("10.0.0.8", "dev_box.local", "备注"));
        Assert.Empty(HostsRules.CheckGroupName("本机"));
        Assert.NotEmpty(HostsRules.CheckGroupName("   "));
    }

    [Fact]
    public void Duplicates_FlagsOnlyTheLaterEnabledCopy()
    {
        var doc = Doc(
            Group("a", true, Map("1.1.1.1", "app.local"), Map("2.2.2.2", "App.local")),
            Group("b", false, Map("3.3.3.3", "app.local")));
        var dupes = HostsRules.DuplicateIds(doc);
        Assert.Single(dupes);
        Assert.Contains(doc.Groups[0].Entries[1].Id, dupes);
    }
}
