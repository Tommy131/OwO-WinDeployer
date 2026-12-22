using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OwOWinDeployer.App.Services.Infra;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>A pet that can be chosen. <see cref="File"/> is null for the ones that come with the app.</summary>
public sealed record PetEntry(PetDesign Design, string? File)
{
    public bool IsBuiltIn => File == null;
}

/// <summary>The built-in pets and the ones in the user's pet folder.</summary>
public static class PetLibrary
{
    public const string Extension = ".pet.json", DefaultId = "owl";
    /// <summary>The first one is the fallback.</summary>
    public static readonly string[] BuiltInIds = { DefaultId, "budgie", "budgie-blue", "hamster", "cat" };

    private static readonly Lazy<IReadOnlyList<PetEntry>> BuiltIn = new(() => BuiltInIds.Select(id => new PetEntry(PetDesign.Parse(ReadBuiltIn(id)), null)).ToList());

    public static string Folder { get; private set; } = Path.Combine(AppPaths.DataRoot, "pets");

    private static string ReadBuiltIn(string id)
    {
        using var stream = typeof(PetLibrary).Assembly.GetManifestResourceStream($"Pets.{id}{Extension}") ?? throw new FileNotFoundException(id);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static IReadOnlyList<PetEntry>? _pets;
    private static IReadOnlyList<string> _problems = Array.Empty<string>();
    private static FileSystemWatcher? _watcher;

    /// <summary>A pet was added, removed or edited. Raised on the thread that called <see cref="Watch"/>.</summary>
    public static event Action? Changed;

    /// <summary>Everything that can be used.</summary>
    public static IReadOnlyList<PetEntry> Pets { get { if (_pets == null) Read(); return _pets!; } }
    /// <summary>Files in the folder that cannot be used, and why.</summary>
    public static IReadOnlyList<string> Problems { get { _ = Pets; return _problems; } }

    /// <summary>The chosen pet, or the owl when it is gone or broken.</summary>
    public static PetDesign Get(string? id) => (Pets.FirstOrDefault(p => p.Design.Id == id) ?? BuiltIn.Value[0]).Design;

    public static void Reload() { Read(); Changed?.Invoke(); }

    private static void Read()
    {
        var pets = new List<PetEntry>(BuiltIn.Value);
        var problems = new List<string>();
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
                catch (Exception e) when (e is PetDesignException or IOException or UnauthorizedAccessException) { problems.Add($"{Path.GetFileName(file)}: {e.Message}"); }
            }
        (_pets, _problems) = (pets, problems);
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
        (_watcher, _pets, Folder) = (null, null, folder);
    }

    public static bool IsBuiltInId(string id) => BuiltInIds.Contains(id);

    /// <summary>Put a pet into the folder. One with the same id is replaced; the built-in ones cannot be.</summary>
    public static void Install(PetDesign design)
    {
        if (IsBuiltInId(design.Id)) throw new PetDesignException("sameId", design.Id);
        EnsureFolder();
        // The id is checked, so it is safe as a file name. A hand-named file with the same id gives way.
        foreach (var old in Pets.Where(p => p.Design.Id == design.Id && p.File != null)) File.Delete(old.File!);
        var target = Path.Combine(Folder, design.Id + Extension);
        File.WriteAllText(target + ".tmp", design.Source, new UTF8Encoding(false));
        File.Move(target + ".tmp", target, overwrite: true);
        Reload();
    }

    public static void Remove(PetEntry pet) { if (pet.File == null) return; File.Delete(pet.File); Reload(); }

    /// <summary>A copy to work on, under a new id. Returns the file.</summary>
    public static string SaveAsTemplate(PetDesign design)
    {
        EnsureFolder();
        var taken = Pets.Select(p => p.Design.Id).ToHashSet();
        var number = 1;
        while (taken.Contains($"my-pet-{number}") || File.Exists(Path.Combine(Folder, $"my-pet-{number}{Extension}"))) number++;
        var id = $"my-pet-{number}";
        // Edited as text, so that the layout of the file stays readable.
        string Put(string text, string name, string value) => new Regex($"\"{name}\"\\s*:\\s*\"[^\"]*\"").Replace(text, _ => $"\"{name}\": {JsonSerializer.Serialize(value)}", 1);
        var text = Put(Put(Put(design.Source, "id", id), "author", design.Author.Length is > 0 and < 30 ? $"me, after {design.Author}" : "me"), "version", "0.1.0");
        text = new Regex("(\"name\"\\s*:\\s*\\{)([^}]*)(\\})").Replace(text, m => m.Groups[1].Value + Regex.Replace(m.Groups[2].Value, "(:\\s*\"[^\"]*)\"", $"$1 {number}\"") + m.Groups[3].Value, 1);
        PetDesign.Parse(text);
        var file = Path.Combine(Folder, id + Extension);
        File.WriteAllText(file, text, new UTF8Encoding(false));
        Reload();
        return file;
    }
}
