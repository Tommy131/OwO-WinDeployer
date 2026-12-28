using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using OwOWinDeployer.App.Services.Clip;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Services.Launch;
using OwOWinDeployer.App.Services.Net;
using OwOWinDeployer.Core;
using OwOWinDeployer.Core.Backup;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class AppBackupTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "owo-appbackup-" + Guid.NewGuid().ToString("N"));
    private string A => Path.Combine(_temp, "a");
    private string B => Path.Combine(_temp, "b");
    private string Zip => Path.Combine(_temp, "out", "b.zip");

    public AppBackupTests() { Directory.CreateDirectory(A); Directory.CreateDirectory(B); }
    public void Dispose() => Directory.Delete(_temp, true);

    private static readonly string[] Planted =
    {
        "plant-ftp-pass", "plant-cf-token", "plant-quota-key", "plant-cert-pass", "plant-hash", "plant-salt",
        "plant-proxy-pass", "plant-arg-pass", "plant-new-field", "plant-unknown-dpapi",
    };

    private static void Put(string root, string relative, string text)
    {
        var file = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    private static string Text(string root, string relative) => File.ReadAllText(Path.Combine(root, relative));
    private static JsonNode Json(string root, string relative) => JsonNode.Parse(Text(root, relative))!;
    private static string Plain(JsonNode? node) => Dpapi.Unprotect(node!.GetValue<string>());
    private static string Q(string value) => JsonSerializer.Serialize(value);

    private static void Fill(string root)
    {
        Put(root, "settings.json", """
            { "Theme": "dark", "Language": "de", "DevRoot": "Q:\\dev", "InstallPaths": { "1password": "Q:\\1p" }, "WidgetSpot": { "X": 5, "Y": 6 },
              "KeyWidgetPet": "cat", "ProxyUrl": "socks5://me:plant-proxy-pass@proxy:1080" }
            """);
        Put(root, "launcher.json", """{ "Version": 1, "Items": [ { "Id": "1", "Title": "tool", "Target": "x.exe", "Args": "--password plant-arg-pass -v" } ] }""");
        Put(root, "backup.json", """{ "destination": "Q:\\backup", "skipped": [], "custom": [] }""");
        Put(root, "ftp.json", $$"""{ "Port": 2121, "CertPassword": "plant-cert-pass", "Users": [ { "Name": "u", "PasswordHash": "plant-hash", "PasswordSalt": "plant-salt" } ] }""");
        Put(root, "ftp-clients.json", $$"""[ { "Name": "s", "Host": "h", "Port": 21, "UserName": "me", "PasswordEnc": {{Q(Dpapi.Protect("plant-ftp-pass"))}}, "KeyPath": "Q:\\id" } ]""");
        Put(root, "cloudflare.json", $$"""{ "TokenProtected": {{Q(Dpapi.Protect("plant-cf-token"))}}, "IntervalSeconds": 600, "NewApiToken": "plant-new-field", "Mystery": {{Q(Dpapi.Protect("plant-unknown-dpapi"))}} }""");
        Put(root, "quota.json", $$"""[ { "Id": "q", "Provider": "DeepSeek", "KeyEnc": {{Q(Dpapi.Protect("plant-quota-key"))}} } ]""");
        Put(root, "gnome-remote-desktop.json", """{ "Version": 1, "Profiles": [ { "Id": "g", "Host": "h", "PasswordSaved": true } ] }""");
        Put(root, "pet-care.json", """{ "Format": 1, "DaysTogether": 12, "Names": { "cat": "Mimi" }, "Pets": { "cat": { "Bond": 120, "MetOn": "2026-01-02", "Home": { "Days": ["2026-01-02"], "Had": { "blanket": "2026-01-03" } } } } }""");
        Put(root, "pet-diary\\cat\\2026-01.json", """[ { "Day": "2026-01-02", "Kind": "Met" } ]""");
        Put(root, "pets\\mine.pet.json", """{ "id": "mine" }""");
        Put(root, "song-moods.json", """{ "AB": "Happy" }""");
        foreach (var never in new[] { "ftp_trust.json", "logs\\a.log", "reports\\r.json", "quota\\q.json", "clipsync-history.json", "ftp-autocert.pfx", "fleet-controller\\fleet.json", "restore-undo\\undo-1.zip", "pets\\note.txt" })
            Put(root, never, "plant-never");
    }

    private BackupManifest Pack(bool secrets = false)
    {
        var tokens = PathTokens.ForMachine(new PathResolver(new Dictionary<string, string>()), A);
        var report = BackupWriter.Create(Zip, new BackupRequest { Sources = AppData.Scan(A), IncludeSecrets = secrets }, tokens);
        Assert.Empty(report.Skipped);
        return report.Manifest;
    }

    private StartRestoreResult? Restore_(bool keepPets = false, string machine = "elsewhere", Action<string, byte[]?>? write = null)
    {
        var plan = AppRestore.Plan(Zip, B, machine);
        PendingRestore.Stage(B, AppRestore.ToStage(plan, B, keepPets, otherComputer: machine != Environment.MachineName));
        return PendingRestore.ApplyAtStart(B, write);
    }

    private string Everything()
    {
        using var zip = ZipFile.OpenRead(Zip);
        var all = new StringBuilder();
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            all.Append(reader.ReadToEnd());
        }
        return all.ToString();
    }

    [Fact]
    public void WithoutSecrets_ThePackageHoldsNone_AndNothingThatIsNotListed()
    {
        Fill(A);
        var manifest = Pack();
        var all = Everything();
        foreach (var secret in Planted)
        {
            Assert.DoesNotContain(secret, all);
            Assert.DoesNotContain(Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)), all);
        }
        Assert.DoesNotContain("AQAAANCMnd8", all);
        Assert.DoesNotContain("plant-never", all);
        Assert.All(manifest.Files, f => Assert.StartsWith("%OWODATA%\\", f.Path));
        Assert.Equal(BackupManifest.CurrentAppFormat, manifest.AppFormat);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Clipboard_backup_carries_settings_but_no_device_identity_or_removals(bool includeSecrets)
    {
        Put(A, "clipsync.json", """{ "InstanceId": "clip-origin-id", "DeviceName": "clip-origin-name", "Port": 49500, "AutoApplyToLocal": true }""");
        Put(A, "clipsync-removed.json", """["clip-removed-id"]""");

        var files = Pack(includeSecrets).Files;
        Assert.EndsWith(@"\clipsync.json", Assert.Single(files).Path);
        var backup = Everything();
        foreach (var omitted in new[] { "InstanceId", "DeviceName", "clip-origin-id", "clip-origin-name", "clip-removed-id" })
            Assert.DoesNotContain(omitted, backup);

        var plan = AppRestore.Plan(Zip, B);
        var file = Assert.Single(AppRestore.ToStage(plan, B, false, true));
        var restored = JsonNode.Parse(AppRestore.Merge(file.Path, file.Content!, null, true))!;
        Assert.Null(restored["InstanceId"]);
        Assert.Null(restored["DeviceName"]);
        Assert.Equal(49500, (int)restored["Port"]!);
        Assert.True((bool)restored["AutoApplyToLocal"]!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Legacy_clipboard_backup_ignores_source_identity_and_keeps_destination_identity(bool otherComputer)
    {
        const string relative = "clipsync.json";
        const string oldConfig = """{ "InstanceId": "old-source", "DeviceName": "Old source", "Port": 49500 }""";
        Put(A, relative, oldConfig);
        var previousWriter = new Collected
        {
            Source = AppData.Connections, Name = AppData.Connections, Transform = (_, bytes, _) => bytes,
        };
        var path = Path.Combine(A, relative);
        previousWriter.Files.Add(new FoundFile(path, false, new FileInfo(path).Length));
        var tokens = PathTokens.ForMachine(new PathResolver(new Dictionary<string, string>()), A);
        BackupWriter.Create(Zip, new BackupRequest { Sources = [previousWriter] }, tokens);

        Put(B, relative, """{ "InstanceId": "target-id", "DeviceName": "Target name", "Port": 47655 }""");
        var plan = AppRestore.Plan(Zip, B, otherComputer ? "elsewhere" : Environment.MachineName);
        var file = Assert.Single(AppRestore.ToStage(plan, B, false, otherComputer));
        Assert.Null(JsonNode.Parse(file.Content!)!["InstanceId"]);
        Assert.Null(JsonNode.Parse(file.Content!)!["DeviceName"]);

        // Apply the same merge used at startup, including for previously staged restores.
        var local = File.ReadAllBytes(Path.Combine(B, relative));
        foreach (var incoming in new[] { file.Content!, Encoding.UTF8.GetBytes(oldConfig) })
        {
            var restored = JsonNode.Parse(AppRestore.Merge(relative, incoming, local, otherComputer))!;
            Assert.Equal("target-id", (string)restored["InstanceId"]!);
            Assert.Equal("Target name", (string)restored["DeviceName"]!);
            Assert.Equal(49500, (int)restored["Port"]!);
            var fresh = JsonNode.Parse(AppRestore.Merge(relative, incoming, null, otherComputer))!;
            Assert.Null(fresh["InstanceId"]);
            Assert.Null(fresh["DeviceName"]);
        }
    }

    [Fact]
    public void RestoredIntoAnEmptyFolder_EverythingIsThere_ExceptWhatBelongsToTheOtherComputer()
    {
        Fill(A);
        Pack();
        Assert.True(Restore_()!.Ok);

        var settings = Json(B, "settings.json");
        Assert.Equal(("dark", "de", "cat"), ((string)settings["Theme"]!, (string)settings["Language"]!, (string)settings["KeyWidgetPet"]!));
        Assert.Equal("socks5://proxy:1080", (string)settings["ProxyUrl"]!);
        Assert.Null(settings["DevRoot"]);
        Assert.Null(settings["InstallPaths"]);
        Assert.Null(settings["WidgetSpot"]);
        foreach (var same in new[] { "pet-care.json", "pet-diary\\cat\\2026-01.json", "pets\\mine.pet.json", "song-moods.json" })
            Assert.True(JsonNode.DeepEquals(Json(A, same), Json(B, same)), same);
        Assert.Equal("h", (string)Json(B, "ftp-clients.json")[0]!["Host"]!);
        Assert.Equal(600, (int)Json(B, "cloudflare.json")["IntervalSeconds"]!);
        Assert.False((bool)Json(B, "gnome-remote-desktop.json")["Profiles"]![0]!["PasswordSaved"]!);
        Assert.False(PendingRestore.Exists(B));
        Assert.Null(PendingRestore.ApplyAtStart(B));
    }

    [Fact]
    public void WithSecrets_TheyArriveEncryptedAgain_AndNeverWaitDecrypted()
    {
        Fill(A);
        Pack(secrets: true);
        var plan = AppRestore.Plan(Zip, B, "elsewhere");
        PendingRestore.Stage(B, AppRestore.ToStage(plan, B, false, true));
        var waiting = string.Concat(Directory.GetFiles(Path.Combine(B, "restore-pending")).Select(File.ReadAllText));
        Assert.DoesNotContain("plant-ftp-pass", waiting);
        Assert.DoesNotContain("plant-cf-token", waiting);
        Assert.True(PendingRestore.ApplyAtStart(B)!.Ok);

        Assert.Equal("plant-ftp-pass", Plain(Json(B, "ftp-clients.json")[0]!["PasswordEnc"]));
        Assert.Equal("plant-cf-token", Plain(Json(B, "cloudflare.json")["TokenProtected"]));
        Assert.Equal("plant-quota-key", Plain(Json(B, "quota.json")[0]!["KeyEnc"]));
        Assert.Equal("plant-hash", (string)Json(B, "ftp.json")["Users"]![0]!["PasswordHash"]!);
        // Encrypting again gives other bytes, and is still the same.
        Assert.All(AppRestore.Plan(Zip, A, Environment.MachineName), g => Assert.Equal(RestoreStatus.Same, g.Status));
    }

    [Fact]
    public void ThisComputersPasswordsStay_ButNotForAnotherServer()
    {
        Fill(A);
        Pack();
        var mine = Dpapi.Protect("local-pass");
        Put(B, "ftp-clients.json", $$"""[ { "Name": "s", "Host": "h", "Port": 21, "UserName": "me", "PasswordEnc": {{Q(mine)}} } ]""");
        Put(B, "settings.json", """{ "ProxyUrl": "socks5://you:local@proxy:1080", "DevRoot": "R:\\here" }""");
        Restore_();
        Assert.Equal("local-pass", Plain(Json(B, "ftp-clients.json")[0]!["PasswordEnc"]));
        Assert.Equal("socks5://you:local@proxy:1080", (string)Json(B, "settings.json")["ProxyUrl"]!);
        Assert.Equal("R:\\here", (string)Json(B, "settings.json")["DevRoot"]!);

        Put(B, "ftp-clients.json", $$"""[ { "Name": "s", "Host": "other", "Port": 21, "UserName": "me", "PasswordEnc": {{Q(mine)}} } ]""");
        Restore_();
        Assert.Null(Json(B, "ftp-clients.json")[0]!["PasswordEnc"]);
    }

    [Fact]
    public void APetSaveThatIsHere_IsShownAndKept_OrReplacedWithItsDiary()
    {
        Fill(A);
        Pack();
        const string here = """{ "DaysTogether": 3, "Pets": { "owl": { "Bond": 1, "MetOn": "2026-02-02" } } }""";
        Put(B, "pet-care.json", here);
        Put(B, "pet-diary\\owl\\2026-02.json", "[]");

        var plan = AppRestore.Plan(Zip, B, "elsewhere");
        var (local, backup) = AppRestore.PetConflict(plan.Single(g => g.Group == AppData.Pets), B, id => id)!.Value;
        Assert.Equal((3, "owl"), (local.Days, local.Pets.Single().Name));
        Assert.Equal((12, "Mimi"), (backup.Days, backup.Pets.Single().Name));

        Restore_(keepPets: true);
        Assert.Equal(here, Text(B, "pet-care.json"));
        Assert.False(File.Exists(Path.Combine(B, "pet-diary\\cat\\2026-01.json")));
        Assert.True(File.Exists(Path.Combine(B, "pets\\mine.pet.json")));

        Restore_(keepPets: false);
        Assert.Equal(12, (int)Json(B, "pet-care.json")["DaysTogether"]!);
        Assert.Equal(["blanket"], new PetCare(System.IO.Path.Combine(B, "pet-care.json")).Household.Pets["cat"].Home!.Had.Keys);
        Assert.False(File.Exists(Path.Combine(B, "pet-diary\\owl\\2026-02.json")));
    }

    [Fact]
    public void Undo_GoesThroughTheNextStartToo()
    {
        Fill(A);
        Pack();
        Put(B, "song-moods.json", """{ "CD": "Sad" }""");
        Restore_();
        var undo = Assert.Single(Directory.GetFiles(PendingRestore.UndoFolder(B), "undo-*.zip"));

        var back = new List<PendingFile>();
        Assert.Empty(Restore.Undo(undo, (path, content) => { back.Add(new(Path.GetRelativePath(B, path), content, Exact: true)); return true; }));
        PendingRestore.Stage(B, back, consume: Path.GetFileName(undo));
        Assert.True(File.Exists(Path.Combine(B, "settings.json")));
        Assert.True(PendingRestore.ApplyAtStart(B)!.Ok);

        Assert.Equal("""{ "CD": "Sad" }""", Text(B, "song-moods.json"));
        Assert.False(File.Exists(Path.Combine(B, "settings.json")));
        Assert.Empty(Directory.GetFiles(PendingRestore.UndoFolder(B)));
    }

    [Fact]
    public void ACrashHalfway_IsFinishedAtTheNextStart_AndCanStillBeUndone()
    {
        Fill(A);
        Pack();
        Put(B, "song-moods.json", "{}");
        var plan = AppRestore.Plan(Zip, B, "elsewhere");
        PendingRestore.Stage(B, AppRestore.ToStage(plan, B, false, true));
        var writes = 0;
        // The process dies: nothing is rolled back, the manifest stays.
        PendingRestore.ApplyAtStart(B, (path, content) => { if (++writes > 2) throw new OutOfMemoryException(); File.WriteAllText(path, "half"); });
        Assert.False(PendingRestore.Exists(B));   // an unexpected failure puts it aside instead of repeating it
        Directory.Move(Path.Combine(B, "restore-failed"), Path.Combine(B, "restore-pending"));

        Assert.True(PendingRestore.ApplyAtStart(B)!.Ok);
        Assert.Equal("de", (string)Json(B, "settings.json")["Language"]!);
        var undo = Assert.Single(Directory.GetFiles(PendingRestore.UndoFolder(B), "undo-*.zip"));
        Restore.Undo(undo);
        Assert.Equal("{}", Text(B, "song-moods.json"));
    }

    [Fact]
    public void AFileThatCannotBeWritten_LeavesEverythingAsItWas()
    {
        Fill(A);
        Pack();
        Put(B, "settings.json", """{ "Theme": "light" }""");
        var writes = 0;
        var result = Restore_(write: (path, content) => { if (++writes > 1) throw new IOException("locked"); File.WriteAllBytes(path, content!); });
        Assert.False(result!.Ok);
        Assert.Equal("""{ "Theme": "light" }""", Text(B, "settings.json"));
        Assert.False(PendingRestore.Exists(B));
    }

    [Fact]
    public void ABrokenPendingFolder_NeverStopsTheStart()
    {
        Put(B, "restore-pending\\pending.json", "not json");
        Assert.False(PendingRestore.ApplyAtStart(B)!.Ok);
        Assert.Null(PendingRestore.ApplyAtStart(B));
        Put(B, "restore-pending\\00001", "half staged");
        Assert.Null(PendingRestore.ApplyAtStart(B));
        Put(B, "restore-pending\\pending.json", """{ "Version": 1, "Files": [ { "Path": "..\\x.json" } ] }""");
        Put(_temp, "b\\x.json", "stays");
        Assert.False(PendingRestore.ApplyAtStart(B)!.Ok);
    }

    [Theory]
    [InlineData("..\\settings.json")]
    [InlineData("pets\\..\\..\\a.pet.json")]
    [InlineData("C:\\Windows\\a.pet.json")]
    [InlineData("pets\\con.pet.json")]
    [InlineData("pets\\a.pet.json:x.pet.json")]
    [InlineData("settings.json.")]
    [InlineData("ftp_trust.json")]
    [InlineData("logs\\app.log")]
    public void OtherPaths_AreNotRestored(string relative)
    {
        Assert.Null(AppData.GroupOf(relative));
        Assert.Throws<InvalidDataException>(() => PendingRestore.Stage(B, new[] { new PendingFile(relative, new byte[] { 1 }) }));
    }

    [Fact]
    public void APackageThatLies_IsRefused()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Zip)!);
        void Make(string json)
        {
            File.Delete(Zip);
            using var zip = ZipFile.Open(Zip, ZipArchiveMode.Create);
            using (var w = new StreamWriter(zip.CreateEntry("manifest.json").Open())) w.Write(json);
            using var f = new StreamWriter(zip.CreateEntry("files/1").Open());
            f.Write("{}");
        }
        static string Item(string source, string path) => $$"""{ "entry": "files/1", "source": "{{source}}", "path": {{Q(path)}} }""";

        Make($$"""{ "schema": 1, "appFormat": 1, "files": [ {{Item("app:settings", "%OWODATA%\\..\\settings.json")}}, {{Item("app:pets", "%OWODATA%\\settings.json")}} ] }""");
        Assert.All(AppRestore.Plan(Zip, B), g => Assert.Equal((0, 1), (g.Files.Count, g.Refused)));
        Make($$"""{ "schema": 1, "appFormat": 9, "files": [ {{Item("app:settings", "%OWODATA%\\settings.json")}} ] }""");
        Assert.Equal(RestoreStatus.Blocked, AppRestore.Plan(Zip, B).Single().Status);

        // A pick of the user's cannot be used to write into the running app.
        var tokens = PathTokens.ForMachine(new PathResolver(new Dictionary<string, string>()), B);
        Make("""{ "schema": 1, "custom": [ { "id": "c", "name": "n", "path": "%OWODATA%\\settings.json" } ], "files": [ { "entry": "files/1", "source": "custom:c", "path": "%OWODATA%\\settings.json" } ] }""");
        Assert.Equal(RestoreStatus.Blocked, Restore.Plan(Zip, Array.Empty<Recipe>(), tokens).Single().Status);
    }

    [Fact]
    public void NicknameAndPicture_ArriveUnchanged()
    {
        // The picture is a long run of base64, which must not be taken for a key.
        var picture = Convert.ToBase64String(Enumerable.Range(0, 60_000).Select(i => (byte)(i * 7919 >> 3)).ToArray());
        Put(A, "profile.json", $$"""{ "Name": "小欧", "Picture": {{Q(picture)}} }""");
        Pack();
        Restore_();
        Assert.Equal("小欧", Json(B, "profile.json")["Name"]!.GetValue<string>());
        Assert.Equal(picture, Json(B, "profile.json")["Picture"]!.GetValue<string>());
    }

    [Fact]
    public void OnlyTheKnownSecretFields_AreDroppedByName()
    {
        // A new field whose name looks like a secret has to be decided on here.
        var types = new[]
        {
            typeof(AppSettings), typeof(FtpServerConfig), typeof(FtpUser), typeof(FtpGroup), typeof(FtpMount), typeof(FtpClientProfile), typeof(FtpClientGroup),
            typeof(CloudflareConfig), typeof(DdnsBinding), typeof(QuotaAccount), typeof(ClipSyncConfig), typeof(GnomeRemoteProfile), typeof(LaunchItem), typeof(BackupSettings),
        };
        var names = types.SelectMany(t => t.GetProperties()).Where(p => p.CanWrite).Select(p => p.Name).Distinct().ToList();
        var all = new JsonObject();
        foreach (var name in names) all[name] = "x";
        var kept = (JsonObject)AppDataSecrets.Parse(AppDataSecrets.Export(AppDataSecrets.Bytes(all), true, false, _ => "")!)!;
        Assert.Equal(new[] { "CertPassword", "KeyEnc", "PasswordEnc", "PasswordHash", "PasswordSalt", "PasswordSaved", "TokenProtected" },
            names.Where(n => !kept.ContainsKey(n)).Order(StringComparer.Ordinal));
    }
}
