using System.IO;
using System.Text.Json;
using OwOWinDeployer.Core.Net;

namespace OwOWinDeployer.App.Services.Net;

/// <summary>The notes of the hosts page, by address and hostname. They stay in the data folder of the app, because text
/// behind a mapping in the hosts file itself can stop Windows from resolving it.</summary>
public sealed class HostsNotes
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly string _path;
    private readonly Dictionary<string, string> _notes = new(StringComparer.OrdinalIgnoreCase);

    public HostsNotes(string path)
    {
        _path = path;
        try
        {
            if (!File.Exists(path)) return;
            foreach (var (key, note) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new()) _notes[key] = note;
        }
        catch { /* unreadable: the mappings still work without notes */ }
    }

    /// <summary>Give the entries their notes. One that the file itself still carries is newer and wins.</summary>
    public void Attach(HostsDocument doc)
    {
        foreach (var entry in doc.Entries)
            if (entry.Note.Length == 0 && _notes.TryGetValue(Key(entry), out var note)) entry.Note = note;
    }

    /// <summary>Remember the notes as they are on the page. With <paramref name="prune"/>, forget those of mappings that
    /// are gone; without it they stay, since changes that are not written yet can still be given up.</summary>
    public void Save(HostsDocument doc, bool prune = false)
    {
        var before = new Dictionary<string, string>(_notes);
        if (prune) _notes.Clear();
        foreach (var entry in doc.Entries)
            if (entry.Note.Trim().Length > 0) _notes[Key(entry)] = entry.Note.Trim();
            else _notes.Remove(Key(entry));
        if (before.Count == _notes.Count && before.All(n => _notes.TryGetValue(n.Key, out var note) && note == n.Value)) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_notes, Options));
        }
        catch { /* a note is a convenience */ }
    }

    private static string Key(HostsEntry entry) => entry.Address.Trim() + " " + entry.Host.Trim();
}
