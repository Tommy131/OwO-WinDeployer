using System.Collections.ObjectModel;
using System.IO;
using System.Security;
using System.Text.RegularExpressions;
using System.Windows;
using OwOWinDeployer.Core.I18n;
using OwOWinDeployer.Core.Util;

namespace OwOWinDeployer.App.ViewModels.Sys;

/// <summary>A variable on the page. Nothing here reaches the registry before the page is saved.</summary>
public sealed class EnvVarRow : ObservableObject
{
    private static readonly Regex Secret = new(
        @"PASSWORD|PASSWD|SECRET|TOKEN|CREDENTIAL|API_?KEY|(^|[_-])(PWD|KEY|PAT)($|[_-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly Action _changed;

    public EnvVarRow(EnvValue? before, string name, Action changed)
        => (Before, _name, _value, _changed) = (before, before?.Name ?? name, before?.Raw ?? "", changed);

    /// <summary>What the registry holds; null for a variable that is new.</summary>
    public EnvValue? Before { get; }

    private string _name;
    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(); } }

    private string _value;
    /// <summary>The unexpanded text.</summary>
    public string Value { get => _value; set { if (Set(ref _value, value)) Raise(); } }

    private bool _removed;
    public bool IsRemoved { get => _removed; set { if (Set(ref _removed, value)) Raise(); } }

    private bool _revealed;
    public bool IsRevealed { get => _revealed; set { if (Set(ref _revealed, value)) Raise(); } }

    public bool IsSecret => Secret.IsMatch(_name);
    public bool IsMasked => IsSecret && !_revealed && _value.Length > 0;
    public string Shown => IsMasked ? "••••••••" : _value;
    public bool IsList => !IsMasked && !_removed && (_value.Contains(';') || TrimmedName.Equals("Path", StringComparison.OrdinalIgnoreCase));

    public string TrimmedName => _name.Trim();
    public bool IsRenamed => Before != null && !Before.Name.Equals(TrimmedName, StringComparison.OrdinalIgnoreCase);
    public bool IsChanged => _removed || Before == null || IsRenamed || Before.Raw != _value;
    public string State => _removed ? Localizer.T("env.state.removed") : Before == null ? Localizer.T("env.state.new")
        : IsChanged ? Localizer.T("env.state.changed") : "";
    public string RevealLabel => Localizer.T(_revealed ? "env.hide" : "env.show");
    public string RemoveLabel => Localizer.T(_removed ? "env.keep" : "common.delete");

    private void Raise() { RaiseAllPropertiesChanged(); _changed(); }

    public IEnumerable<EnvChange> Changes()
    {
        if (!IsChanged) yield break;
        if (Before != null && (_removed || IsRenamed)) yield return new(Before.Name, Before, null);
        if (_removed) yield break;
        var before = IsRenamed ? null : Before;
        yield return new(before?.Name ?? TrimmedName, before, EnvStore.Make(before?.Name ?? TrimmedName, _value, Before));
    }
}

/// <summary>View / edit user or machine (system) environment variables. Saving shows what changes, writes only that,
/// and can be taken back.</summary>
public sealed class EnvVarsViewModel : LocalizedObject
{
    private readonly Func<bool, EnvStore> _store;
    private readonly EnvUndo _undo;
    private Func<string> _noteText = () => "";

    public ObservableCollection<EnvVarRow> Rows { get; } = new();
    public RelayCommand ReloadCommand { get; }
    public RelayCommand AddCommand { get; }
    public RelayCommand RemoveCommand { get; }
    public RelayCommand RevealCommand { get; }
    public RelayCommand EditListCommand { get; }
    public RelayCommand SaveCommand { get; }
    public RelayCommand UndoCommand { get; }

    public EnvVarsViewModel() : this(EnvStore.For, new EnvUndo()) { }

    internal EnvVarsViewModel(Func<bool, EnvStore> store, EnvUndo undo)
    {
        (_store, _undo) = (store, undo);
        ReloadCommand = new RelayCommand(_ => { if (MayDiscard()) Reload(); });
        AddCommand = new RelayCommand(_ => Add());
        RemoveCommand = new RelayCommand(p => { if (p is EnvVarRow r) Remove(r); });
        RevealCommand = new RelayCommand(p => { if (p is EnvVarRow r) r.IsRevealed = !r.IsRevealed; });
        EditListCommand = new RelayCommand(p => { if (p is EnvVarRow r) EditList(r); });
        SaveCommand = new RelayCommand(_ => Save(), _ => IsDirty);
        UndoCommand = new RelayCommand(_ => Undo(), _ => CanUndo);
        Reload();
    }

    private bool _machine;
    public bool IsMachine
    {
        get => _machine;
        set
        {
            if (value == _machine) return;
            if (MayDiscard()) { _machine = value; Reload(); }
            OnPropertyChanged(nameof(IsMachine));
            OnPropertyChanged(nameof(IsUser));
        }
    }
    public bool IsUser { get => !_machine; set { if (value) IsMachine = false; } }

    private EnvVarRow? _selectedRow;
    public EnvVarRow? SelectedRow { get => _selectedRow; set => Set(ref _selectedRow, value); }

    public string Note => _noteText();
    private void Say(Func<string> text) { _noteText = text; OnPropertyChanged(nameof(Note)); }

    public bool IsDirty => Rows.Any(r => r.IsChanged);
    public bool CanUndo => _undo.Last(_machine) != null;

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        foreach (var row in Rows) row.RaiseAllPropertiesChanged();
    }

    private void RaiseDirty() { OnPropertyChanged(nameof(IsDirty)); OnPropertyChanged(nameof(CanUndo)); }

    /// <summary>Asked before another page opens. The edits stay, but nothing there shows that they are not saved.</summary>
    public bool MayLeave() => !IsDirty || Dialogs.Choose(Localizer.T("env.leave.body"), Localizer.T("env.title"), MessageBoxImage.Information,
        new DialogChoice(Localizer.T("env.leave.go")), new DialogChoice(Localizer.T("env.leave.stay"), IsDefault: true, IsCancel: true)) == 0;

    /// <summary>Asked before the edits are lost.</summary>
    public bool MayDiscard() => !IsDirty
        || Dialogs.ConfirmDanger(Localizer.T("env.discard.body"), Localizer.T("env.title"), Localizer.T("env.discard.action"));

    private void Reload()
    {
        Rows.Clear();
        try
        {
            foreach (var v in _store(_machine).Read()) Rows.Add(new EnvVarRow(v, v.Name, RaiseDirty));
            Say(() => Localizer.T(_machine ? "env.note.machine" : "env.note.user"));
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            Say(() => Localizer.Format("env.note.loadFail", ex.Message));
        }
        RaiseDirty();
    }

    private void Add()
    {
        var name = "NEW_VAR";
        for (var n = 2; Rows.Any(r => r.TrimmedName.Equals(name, StringComparison.OrdinalIgnoreCase)); n++) name = $"NEW_VAR_{n}";
        var row = new EnvVarRow(null, name, RaiseDirty);
        Rows.Insert(0, row);
        SelectedRow = row;
        RaiseDirty();
    }

    private void Remove(EnvVarRow row)
    {
        if (row.Before == null) Rows.Remove(row); else row.IsRemoved = !row.IsRemoved;
        RaiseDirty();
    }

    private static void EditList(EnvVarRow row)
    {
        var dlg = new PathListDialog(row.TrimmedName, row.Value) { Owner = Application.Current.MainWindow };
        if (dlg.ShowDialog() == true) row.Value = dlg.Value;
    }

    /// <summary>Why the rows cannot be saved; null when they can.</summary>
    internal string? Problem()
    {
        var names = Rows.Where(r => !r.IsRemoved).Select(r => r.TrimmedName).ToList();
        if (names.Any(n => n.Length == 0 || n.Contains('='))) return Localizer.T("env.problem.name");
        var twice = names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        return twice == null ? null : Localizer.Format("env.problem.twice", twice.Key);
    }

    private void Save()
    {
        if (Problem() is { } problem) { Say(() => problem); return; }
        var changes = Rows.SelectMany(r => r.Changes()).ToList();
        if (changes.Count == 0) return;
        if (Dialogs.Show(Localizer.Format("env.save.body", List(changes)), Localizer.T(_machine ? "env.scope.machine" : "env.scope.user"),
                MessageBoxButton.OKCancel, MessageBoxImage.Question, Localizer.T("common.save")) != MessageBoxResult.OK) return;
        Commit(changes);
    }

    internal void Commit(List<EnvChange> changes)
    {
        var step = new EnvUndo.Step(DateTime.Now, _machine, changes);
        if (!_undo.Add(step)) { _undo.Drop(step); Say(() => Localizer.T("env.note.noUndo")); return; }
        if (!Write(changes)) { _undo.Drop(step); RaiseDirty(); return; }
        AuditLog.Action($"保存环境变量（{(_machine ? "系统" : "用户")}）：{Audit(changes)}");
        Reload();
        Say(() => Localizer.T("env.note.saved"));
    }

    private void Undo()
    {
        if (_undo.Last(_machine) is not { } step || !MayDiscard()) return;
        var back = step.Changes.Select(c => new EnvChange(c.Name, c.After, c.Before)).ToList();
        if (Dialogs.Show(Localizer.Format("env.undo.body", step.When.ToString("g"), List(back)), Localizer.T("env.undo"),
                MessageBoxButton.OKCancel, MessageBoxImage.Question, Localizer.T("env.undo.action")) != MessageBoxResult.OK) return;
        TakeBack(step, back);
    }

    internal void TakeBack(EnvUndo.Step step, List<EnvChange> back)
    {
        if (!Write(back)) return;
        _undo.Drop(step);
        AuditLog.Action($"撤销环境变量的保存（{(_machine ? "系统" : "用户")}）：{Audit(back)}");
        Reload();
        Say(() => Localizer.T("env.note.undone"));
    }

    private bool Write(List<EnvChange> changes)
    {
        try
        {
            var moved = _store(_machine).Apply(changes);
            if (moved.Count == 0) return true;
            Say(() => Localizer.Format("env.note.moved", string.Join(", ", moved)));
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException) { Say(() => Localizer.T("env.note.removeAdmin")); }
        catch (Exception ex) when (ex is IOException or ArgumentException) { Say(() => Localizer.Format("env.note.saveFail", ex.Message)); }
        return false;
    }

    // Names only: values can be secrets, and the user has just seen them.
    private static string List(IEnumerable<EnvChange> changes) => string.Join("\n", changes.Select(c =>
        $"· {Localizer.T(c.Before == null ? "env.change.add" : c.After == null ? "env.change.remove" : "env.change.edit")}  {c.Name}"));

    private static string Audit(IEnumerable<EnvChange> changes) => string.Join("，", changes.Select(c =>
        (c.Before == null ? "新增 " : c.After == null ? "删除 " : "修改 ") + c.Name));
}
