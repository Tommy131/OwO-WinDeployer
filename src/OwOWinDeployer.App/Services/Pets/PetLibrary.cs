using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>A pet that can be chosen. <see cref="File"/> is null for the ones that come with the app.</summary>
public sealed record PetEntry(PetDesign Design, string? File)
{
    public bool IsBuiltIn => File == null;
}

/// <summary>A custom pet file that failed to load, preserved so the user can see and fix it.</summary>
public sealed record BrokenPet(string FileName, string FullPath, string Reason);

/// <summary>The built-in pets and the ones in the user's pet folder.</summary>
public static class PetLibrary
{
    public const string Extension = ".pet.json", DefaultId = "owl";
    /// <summary>The first one is the fallback.</summary>
    public static readonly string[] BuiltInIds = { DefaultId, "budgie", "budgie-blue", "hamster", "cat" };

    private static readonly Lazy<IReadOnlyList<PetEntry>> BuiltIn = new(() => BuiltInIds.Select(id => new PetEntry(PetDesign.Parse(ReadBuiltIn(id)), null)).ToList());

    private static string? _folder;
    public static string Folder => _folder ?? Path.Combine(AppPaths.DataRoot, "pets");

    internal static PetDesign? FindBuiltIn(string? id) => IsBuiltInId(id ?? "")
        ? BuiltIn.Value.First(p => p.Design.Id == id).Design : null;

    private static string ReadBuiltIn(string id)
    {
        using var stream = typeof(PetLibrary).Assembly.GetManifestResourceStream($"Pets.{id}{Extension}") ?? throw new FileNotFoundException(id);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static IReadOnlyList<PetEntry>? _pets;
    private static IReadOnlyList<string> _problems = Array.Empty<string>();
    private static IReadOnlyList<BrokenPet> _broken = Array.Empty<BrokenPet>();
    private static FileSystemWatcher? _watcher;

    /// <summary>A pet was added, removed or edited. Raised on the thread that called <see cref="Watch"/>.</summary>
    public static event Action? Changed;

    /// <summary>Everything that can be used.</summary>
    public static IReadOnlyList<PetEntry> Pets { get { if (_pets == null) Read(); return _pets!; } }
    /// <summary>Files in the folder that cannot be used, and why.</summary>
    public static IReadOnlyList<string> Problems { get { _ = Pets; return _problems; } }
    /// <summary>Structured details of broken custom pet files.</summary>
    public static IReadOnlyList<BrokenPet> BrokenFiles { get { _ = Pets; return _broken; } }

    /// <summary>The chosen pet, or the owl when it is gone or broken.</summary>
    public static PetDesign Get(string? id) => (Pets.FirstOrDefault(p => p.Design.Id == id) ?? BuiltIn.Value[0]).Design;

    public static void Reload() { Read(); Changed?.Invoke(); }

    internal static void Invalidate() { _pets = null; Watch(); }
    internal static void RefreshForCopy() { Read(); Watch(); }

    private static void Read()
    {
        var pets = new List<PetEntry>(BuiltIn.Value);
        var problems = new List<string>();
        var broken = new List<BrokenPet>();
        if (Directory.Exists(Folder))
            foreach (var file in Directory.EnumerateFiles(Folder, "*" + Extension).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    // What did not change stays the same object, so that nobody redraws it.
                    var design = PetDesign.Load(file);
                    if (_pets?.FirstOrDefault(p => p.File == file) is { } known && known.Design.Source == design.Source) design = known.Design;
                    if (pets.Any(p => p.Design.Id == design.Id)) throw new PetDesignException("sameId", design.Id);
                    pets.Add(new PetEntry(design, file));
                }
                catch (Exception e) when (e is PetDesignException or IOException or UnauthorizedAccessException)
                {
                    var name = Path.GetFileName(file);
                    problems.Add($"{name}: {e.Message}");
                    broken.Add(new BrokenPet(name, file, e.Message));
                }
            }
        (_pets, _problems, _broken) = (pets, problems, broken);
    }

    /// <summary>Notice files being edited, so that an author sees every save at once. Call from the UI thread.</summary>
    public static void Watch()
    {
        if (_watcher != null || !Directory.Exists(Folder)) return;
        var ui = SynchronizationContext.Current;
        if (ui == null) return;
        var pending = 0;
        try { _watcher = new FileSystemWatcher(Folder, "*" + Extension) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size }; }
        catch (Exception e) when (e is IOException or ArgumentException) { return; }
        void Later()
        {
            // An editor writes a file in several steps.
            if (Interlocked.Exchange(ref pending, 1) == 1) return;
            Task.Delay(350).ContinueWith(_ => { Volatile.Write(ref pending, 0); ui.Post(_ => Reload(), null); });
        }
        _watcher.Changed += (_, _) => Later();
        _watcher.Created += (_, _) => Later();
        _watcher.Deleted += (_, _) => Later();
        _watcher.Renamed += (_, _) => Later();
        _watcher.EnableRaisingEvents = true;
    }

    private static void EnsureFolder() { Directory.CreateDirectory(Folder); Watch(); }

    /// <summary>For tests: another folder, and nothing remembered.</summary>
    internal static void Use(string folder)
    {
        _watcher?.Dispose();
        (_watcher, _pets, _folder) = (null, null, folder);
    }

    public static bool IsBuiltInId(string id) => BuiltInIds.Contains(id);

    private static readonly Regex IdInText = new("\"id\"\\s*:\\s*\"([^\"]*)\"");

    /// <summary>The files that use this id, by name or inside, also the ones that cannot be loaded: they may be somebody's work.</summary>
    public static IReadOnlyList<string> FilesOf(string id) => !Directory.Exists(Folder) ? Array.Empty<string>()
        : Directory.EnumerateFiles(Folder, "*" + Extension).Where(f => Path.GetFileName(f).Equals(id + Extension, StringComparison.OrdinalIgnoreCase)
            || Pets.Any(p => p.File == f && p.Design.Id == id) || IdInText.Match(File.ReadAllText(f)) is { Success: true } m && m.Groups[1].Value == id).ToList();

    /// <summary>Whether installing it would take the place of something else.</summary>
    public static bool Clashes(PetDesign design) => FilesOf(design.Id).Any(f => File.ReadAllText(f) != design.Source);

    /// <summary>Put a pet into the folder. Files with the same id are moved to <c>replaced</c>; the built-in pets cannot be replaced.</summary>
    public static void Install(PetDesign design)
    {
        if (IsBuiltInId(design.Id)) throw new PetDesignException("sameId", design.Id);
        EnsureFolder();
        // The id is checked, so it is safe as a file name.
        var target = Path.Combine(Folder, design.Id + Extension);
        foreach (var old in FilesOf(design.Id))
        {
            if (old.Equals(target, StringComparison.OrdinalIgnoreCase) && File.ReadAllText(old) == design.Source) continue;
            var replaced = Path.Combine(Folder, "replaced");
            Directory.CreateDirectory(replaced);
            var name = Path.GetFileName(old)[..^Extension.Length];
            File.Move(old, Path.Combine(replaced, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}-{Random()}{Extension}"));
        }
        File.WriteAllText(target + ".tmp", design.Source, new UTF8Encoding(false));
        File.Move(target + ".tmp", target, overwrite: true);
        Reload();
    }

    /// <summary>Beside the one that has its id already: it gets an id of its own. Returns the new one.</summary>
    public static PetDesign InstallBeside(PetDesign design)
    {
        var id = design.Id[..Math.Min(design.Id.Length, 27)].TrimEnd('-') + "-" + Random();
        var copy = PetDesign.Parse(Rename(design.Source, id, 2));
        Install(copy);
        return copy;
    }

    /// <summary>To the Recycle Bin.</summary>
    public static void Remove(PetEntry pet)
    {
        if (pet.File == null) return;
        if (!Trash.Send(new[] { pet.File })) throw new IOException(Localizer.T("startup.remove.trashFail"));
        Reload();
    }

    // Two people's first pets must not have the same id.
    private static string Random() => System.Security.Cryptography.RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 4);

    // Edited as text, so that the layout of the file stays readable.
    private static string Put(string text, string name, string value) => new Regex($"\"{name}\"\\s*:\\s*\"[^\"]*\"").Replace(text, _ => $"\"{name}\": {JsonSerializer.Serialize(value)}", 1);

    private static string Rename(string text, string id, int number)
        => new Regex("(\"name\"\\s*:\\s*\\{)([^}]*)(\\})").Replace(Put(text, "id", id), m => m.Groups[1].Value + Regex.Replace(m.Groups[2].Value, "(:\\s*\"[^\"]*)\"", $"$1 {number}\"") + m.Groups[3].Value, 1);

    /// <summary>A copy to work on, under a new id. Returns the file.</summary>
    public static string SaveAsTemplate(PetDesign design)
    {
        EnsureFolder();
        var taken = Pets.Select(p => p.Design.Id).ToHashSet();
        var number = 1;
        while (taken.Any(t => t == $"my-pet-{number}" || t.StartsWith($"my-pet-{number}-")) || Directory.EnumerateFiles(Folder, $"my-pet-{number}*{Extension}").Any()) number++;
        var id = $"my-pet-{number}-{Random()}";
        var text = Put(Put(Rename(design.Source, id, number), "author", design.Author.Length is > 0 and < 30 ? $"me, after {design.Author}" : "me"), "version", "0.1.0");
        PetDesign.Parse(text);
        var file = Path.Combine(Folder, id + Extension);
        File.WriteAllText(file, text, new UTF8Encoding(false));
        Reload();
        return file;
    }
}
