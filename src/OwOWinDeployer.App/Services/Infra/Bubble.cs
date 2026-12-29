using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using OwOWinDeployer.App.Views.Common;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>One message in the corner of the window.</summary>
/// <param name="key">What it is about. A newer message about the same thing takes its place.</param>
/// <param name="actionText">The name of the one thing that can be done about it, such as "Undo".</param>
/// <remarks>Not a record: <see cref="Left"/> changes, and what is drawn is looked up by the item.</remarks>
public sealed class BubbleItem(string key, string text, bool failed = false, string? actionText = null, Action? run = null)
{
    public string Key { get; } = key;
    public string Text { get; } = text;
    public bool Failed { get; } = failed;
    public string? ActionText { get; } = actionText;
    public Action? Run { get; } = run;

    /// <summary>How long it still stays. What failed stays until it is closed.</summary>
    internal TimeSpan Left { get; set; } = actionText == null ? TimeSpan.FromSeconds(4) : TimeSpan.FromSeconds(8);
}

/// <summary>The messages of one window, without anything that is drawn.</summary>
internal sealed class BubbleList
{
    internal const int Most = 3;
    private readonly List<BubbleItem> _items = new();
    public IReadOnlyList<BubbleItem> Items => _items;

    public void Add(BubbleItem item)
    {
        _items.RemoveAll(i => i.Key == item.Key);
        // Something that failed goes last.
        while (_items.Count >= Most) _items.Remove(_items.FirstOrDefault(i => !i.Failed) ?? _items[0]);
        _items.Add(item);
    }

    public void Remove(BubbleItem item) => _items.Remove(item);

    /// <summary>Time passes. Nothing goes while the pointer or the keyboard is on the messages.</summary>
    /// <returns>Whether a message has gone.</returns>
    public bool Pass(TimeSpan time, bool held)
    {
        if (held) return false;
        foreach (var item in _items.Where(i => !i.Failed)) item.Left -= time;
        return _items.RemoveAll(i => !i.Failed && i.Left <= TimeSpan.Zero) > 0;
    }
}

/// <summary>Says in the corner of the window in use what came of something the user did: saved, copied, deleted, failed.
/// Not for a mistake in a field (say that under the field), progress, or a state that lasts (say those on the page).</summary>
public static class Bubble
{
    /// <summary>It worked. Goes by itself after a few seconds.</summary>
    /// <param name="key">What it is about; messages with the same key replace each other. By default the place that calls.</param>
    public static void Done(string text, string? key = null, string? action = null, Action? run = null,
        [CallerFilePath] string file = "", [CallerMemberName] string member = "")
        => Show(new BubbleItem(key ?? file + member, text, false, action, run));

    /// <summary>It did not work. Stays until it is closed or the same thing works.</summary>
    public static void Failed(string text, string? key = null, string? action = null, Action? run = null,
        [CallerFilePath] string file = "", [CallerMemberName] string member = "")
        => Show(new BubbleItem(key ?? file + member, text, true, action, run));

    /// <summary>One or the other. Nothing is said for an empty text.</summary>
    public static void Tell(bool ok, string text, string? key = null, [CallerFilePath] string file = "", [CallerMemberName] string member = "")
        => Show(new BubbleItem(key ?? file + member, text, !ok));

    /// <summary>For tests: takes the message instead of a window.</summary>
    internal static Action<BubbleItem>? Shown { get; set; }

    private static void Show(BubbleItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Text)) return;
        if (Shown is { } shown) { shown(item); return; }
        if (Application.Current is not { } app) return;
        // After what is going on now: a dialog that is closing should not take the message with it.
        app.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (ModalWindow.InUse() is { } window) BubbleLayer.Of(window)?.Add(item);
        });
    }
}
