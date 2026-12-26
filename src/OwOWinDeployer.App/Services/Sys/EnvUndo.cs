using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.Services.Sys;

/// <summary>What the last saves on the environment variables page changed, so that each can be taken back. Values may
/// be secrets, so the file is encrypted for this Windows account.</summary>
public sealed class EnvUndo
{
    public sealed record Step(DateTime When, bool Machine, List<EnvChange> Changes);

    private const int Most = 10;
    private readonly string _file;
    private readonly List<Step> _steps;

    public EnvUndo(string? file = null)
    {
        _file = file ?? Path.Combine(AppPaths.DataRoot, "env-undo.dat");
        _steps = Load();
    }

    public Step? Last(bool machine) => _steps.LastOrDefault(s => s.Machine == machine);

    /// <summary>Call before the registry is written. False when the step could not be stored; nothing should be saved then.</summary>
    public bool Add(Step step)
    {
        _steps.Add(step);
        while (_steps.Count > Most) _steps.RemoveAt(0);
        return Store();
    }

    public void Drop(Step step) { _steps.Remove(step); Store(); }

    private List<Step> Load()
    {
        try { return DataFile.ReadText(_file) is { } text ? JsonSerializer.Deserialize<List<Step>>(Dpapi.Unprotect(text)) ?? new() : new(); }
        catch (JsonException) { return new(); }
    }

    private bool Store() => DataFile.Write(_file, Dpapi.Protect(JsonSerializer.Serialize(_steps)));
}
