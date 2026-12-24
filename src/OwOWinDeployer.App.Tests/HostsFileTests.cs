using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core.Net;
using Xunit;

namespace OwOWinDeployer.App.Tests;

/// <summary>Hosts file read/write against a temp file: encoding round trip, backup, and the no-op rewrite.</summary>
public class HostsFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "owo-hosts-" + Guid.NewGuid().ToString("N"));

    public HostsFileTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch { /* best effort */ } }

    private string FileOf(string name) => Path.Combine(_dir, name);

    private static bool Contains(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
            if (haystack.Skip(i).Take(needle.Length).SequenceEqual(needle)) return true;
        return false;
    }

    private static HostsDocument Sample()
    {
        var doc = new HostsDocument { Prefix = "# kept" };
        var group = new HostsGroup { Name = "本机" };
        group.Entries.Add(new HostsEntry { Address = "127.0.0.1", Host = "app.local", Note = "备注" });
        doc.Groups.Add(group);
        return doc;
    }

    [Fact]
    public void Write_ThenRead_RoundTrips_AndSecondWriteChangesNothing()
    {
        var path = FileOf("hosts");
        var first = HostsFile.Write(Sample(), path, FileOf("bak"), requireAdmin: false);

        Assert.Equal(HostsWriteStatus.Written, first.Status);
        Assert.Null(first.BackupPath);

        var (doc, created, error) = HostsFile.Read(path, "Imported");
        Assert.Null(error);
        Assert.False(created);
        Assert.Equal("本机", doc.Groups[0].Name);
        Assert.Equal("", doc.Groups[0].Entries[0].Note);   // kept by HostsNotes, not in the file
        Assert.Contains("kept", doc.Prefix);

        var second = HostsFile.Write(doc, path, FileOf("bak"), requireAdmin: false);
        Assert.Equal(HostsWriteStatus.Unchanged, second.Status);
    }

    [Theory]
    [InlineData(936u, "微软保留的注释")]        // a Chinese Windows
    [InlineData(1252u, "Î¢Èí±£ÁôµÄ×¢ÊÍ")]     // the same bytes on a Western European one: odd, but not to be damaged
    [InlineData(0u, null)]                     // whatever this computer uses
    public void Write_OverExistingFile_KeepsABackup_AndPreservesAnsiComments(uint codePage, string? shown)
    {
        HostsEncoding.AnsiCodePage = codePage;
        try { CheckAnsiComments(shown); }
        finally { HostsEncoding.AnsiCodePage = 0; }
    }

    private void CheckAnsiComments(string? shown)
    {
        var path = FileOf("hosts");
        // "微软保留的注释" as GBK bytes — the encoding a Chinese Windows hosts file ships with.
        // Written raw so the test does not depend on the code-pages encoding provider.
        var comment = new byte[] { 0xCE, 0xA2, 0xC8, 0xED, 0xB1, 0xA3, 0xC1, 0xF4, 0xB5, 0xC4, 0xD7, 0xA2, 0xCA, 0xCD };
        var original = new byte[] { (byte)'#', (byte)' ' }.Concat(comment)
            .Concat(new byte[] { (byte)'\r', (byte)'\n' })
            .Concat(System.Text.Encoding.ASCII.GetBytes("127.0.0.1 localhost\r\n")).ToArray();
        System.IO.File.WriteAllBytes(path, original);

        var (doc, _, error) = HostsFile.Read(path, "Imported");
        Assert.Null(error);
        if (shown != null) Assert.Contains(shown, doc.Prefix);
        Assert.Contains("localhost", doc.Prefix);

        var result = HostsFile.Write(doc, path, FileOf("bak"), requireAdmin: false);
        Assert.Equal(HostsWriteStatus.Written, result.Status);
        Assert.NotNull(result.BackupPath);
        // The rewrite keeps the file's own encoding, so the original GBK bytes survive verbatim.
        Assert.True(Contains(System.IO.File.ReadAllBytes(result.BackupPath!), comment));
        Assert.True(Contains(System.IO.File.ReadAllBytes(path), comment));
        Assert.Contains("127.0.0.1 localhost", HostsFile.Read(path, "Imported").Doc.Prefix);
    }

    [Fact]
    public void Notes_AreKeptOutsideTheFile_AndForgottenWithTheirMapping()
    {
        var path = FileOf("hosts-notes.json");
        var doc = Sample();
        new HostsNotes(path).Save(doc);

        doc.Groups[0].Entries[0].Note = "";
        new HostsNotes(path).Attach(doc);
        Assert.Equal("备注", doc.Groups[0].Entries[0].Note);

        // Removed on the page only: the change can still be given up, so the note waits for the write.
        var removed = new HostsDocument();
        new HostsNotes(path).Save(removed);
        doc.Groups[0].Entries[0].Note = "";
        new HostsNotes(path).Attach(doc);
        Assert.Equal("备注", doc.Groups[0].Entries[0].Note);

        new HostsNotes(path).Save(removed, prune: true);
        doc.Groups[0].Entries[0].Note = "";
        new HostsNotes(path).Attach(doc);
        Assert.Equal("", doc.Groups[0].Entries[0].Note);
    }

    [Fact]
    public void ReadBackup_RestoresThePreviousMappings()
    {
        var path = FileOf("hosts");
        HostsFile.Write(Sample(), path, FileOf("bak"), requireAdmin: false);

        var (doc, _, _) = HostsFile.Read(path, "Imported");
        doc.Groups[0].Entries.Add(new HostsEntry { Address = "10.0.0.9", Host = "later.local" });
        var result = HostsFile.Write(doc, path, FileOf("bak"), requireAdmin: false);

        var backups = HostsFile.ListBackups(FileOf("bak"));
        Assert.Single(backups);
        var (restored, restoreError) = HostsFile.ReadBackup(result.BackupPath!, "Imported");
        Assert.Null(restoreError);
        Assert.DoesNotContain(restored!.Entries, e => e.Host == "later.local");
    }

    [Fact]
    public void ElevatedWrite_AppliesOnlyTheContentItWasGivenTheHashOf()
    {
        var target = FileOf("hosts");
        var staged = FileOf("staged");
        System.IO.File.WriteAllText(target, "127.0.0.1 before\r\n");
        var text = HostsText.Render(Sample());
        System.IO.File.WriteAllText(staged, text);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(staged)));

        System.IO.File.AppendAllText(staged, "6.6.6.6 bank.example\r\n");
        Assert.NotEqual(0, HostsElevatedWriter.Apply(new[] { HostsElevatedWriter.Switch, staged, hash }, target));
        Assert.Equal("127.0.0.1 before\r\n", System.IO.File.ReadAllText(target));

        System.IO.File.WriteAllText(staged, text);
        Assert.Equal(0, HostsElevatedWriter.Apply(new[] { HostsElevatedWriter.Switch, staged, hash }, target));
        Assert.Contains(HostsFile.Read(target, "x").Doc.Entries, e => e.Host == "app.local");
    }
}
