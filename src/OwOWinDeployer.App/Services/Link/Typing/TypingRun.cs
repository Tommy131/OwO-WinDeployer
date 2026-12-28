using System.Text;

namespace OwOWinDeployer.App.Services.Link.Typing;

internal sealed record TypingSnapshot(string Field, string Text, int? Caret, bool SingleLine);

internal enum TypingKey { Navigation, Text, Enter, Delete, Shortcut }

internal readonly record struct TypingInput(int Presses, bool Enter = false, bool Delete = false, bool Activity = false, bool Mixed = false)
{
    public bool HasActivity => Presses > 0 || Delete || Activity;
    public TypingInput Add(TypingKey key) => new(
        Math.Min(8192, Presses + (key is TypingKey.Text or TypingKey.Enter ? 1 : 0)),
        Enter || key == TypingKey.Enter, Delete || key == TypingKey.Delete, true, Mixed || key != TypingKey.Text);
}

internal sealed class TypingRun
{
    private TypingSnapshot? _before;
    private int _start, _end;
    private Guid _id;
    private uint _sequence;
    private long _lastObservation, _keyAt, _sentAt = -125;
    private string? _pending;
    private Guid _ending;
    private bool _endAfterUpdate, _deferred;

    private int _presses, _borrowed;
    private long _quarantineUntil;
    // Letters typed before the field was read for the first time look like text that was there already.
    private int _early, _typed, _firstLength;

    public int Revision { get; private set; }
    public bool NeedsBaseline => _before == null;

    public void Shortcut(long now)
    {
        Revision++;
        End();
        _presses = _borrowed = 0;
        _quarantineUntil = now + 3000;
    }

    public void Observe(TypingSnapshot? next, TypingInput input, TypingInput during, long now, bool deferred = false, int? revision = null,
        bool quiet = false)
    {
        if (revision is { } started && started != Revision) return;
        Idle(now);
        if (input.HasActivity || during.HasActivity) _keyAt = now;
        _presses = Math.Min(8192, _presses + Math.Max(0, input.Presses - _borrowed) + during.Presses);
        _borrowed = during.Presses;
        _deferred = deferred;
        _typed = Math.Min(8192, _typed + input.Presses);
        if (input.Mixed || during.Mixed) _early = 0;
        if (deferred) return;

        if (next is { Caret: { } caretPosition } && (caretPosition < 0 || caretPosition > next.Text.Length
            || caretPosition != next.Text.Length && char.IsLowSurrogate(next.Text[caretPosition]))) next = null;
        _lastObservation = now;
        var before = _before;
        _before = next;
        if (_quarantineUntil > now)
        {
            if (next != null && before?.Field == next.Field && before.Text != next.Text) _quarantineUntil = 0;
            ForgetPresses();
            return;
        }
        var enter = input.Enter || during.Enter;
        if (next == null || before == null || before.Field != next.Field)
        {
            if (enter) Finish(); else End();
            ForgetPresses();
            if (next is { Caret: not null } && !input.Mixed && !during.Mixed)
                (_early, _typed, _firstLength) = (input.Presses, 0, next.Text.EnumerateRunes().Count());
            return;
        }
        // A chat box empties itself when the line is sent.
        if (enter && next.Text != before.Text && string.IsNullOrWhiteSpace(next.Text))
        {
            Finish();
            ForgetPresses();
            return;
        }
        var fresh = input.Presses + during.Presses;
        if (next.Text == before.Text)
        {
            if (next.Caret != before.Caret || enter && next.SingleLine)
            {
                if (enter) Finish(); else End();
                ForgetPresses();
            }
            else if (quiet && !during.HasActivity && _id != Guid.Empty && FindEarly(next)) _pending = next.Text[_start.._end];
            return;
        }

        var prefix = 0;
        var prefixLimit = Math.Min(before.Caret ?? before.Text.Length, next.Caret ?? next.Text.Length);
        while (prefix < prefixLimit && before.Text[prefix] == next.Text[prefix]) prefix++;
        if (prefix > 0 && char.IsHighSurrogate(next.Text[prefix - 1])) prefix--;
        var tail = 0;
        while (tail < Math.Min(before.Text.Length, next.Text.Length) - prefix
               && before.Text[^(tail + 1)] == next.Text[^(tail + 1)]) tail++;
        if (tail > 0 && char.IsLowSurrogate(next.Text[^tail])) tail--;
        // Prefer the known caret when repeated characters make the diff ambiguous.
        if (next.Caret is { } caret && caret >= prefix && caret <= next.Text.Length
            && before.Caret is { } previous && previous >= prefix
            && before.Text.AsSpan(previous).SequenceEqual(next.Text.AsSpan(caret)))
            tail = next.Text.Length - caret;
        var end = next.Text.Length - tail;
        var oldEnd = before.Text.Length - tail;
        var growth = next.Text.EnumerateRunes().Count() - before.Text.EnumerateRunes().Count();
        var deletionOnly = fresh == 0 && (input.Delete || during.Delete);
        var allowed = deletionOnly ? growth < 0 && end == prefix
            : _presses > 0 && growth <= Math.Max(8, _presses + 4);
        ForgetPresses();
        if (!allowed || next.Caret is { } actual && actual != end
            || before.Caret is { } oldCaret && oldCaret != oldEnd
            || next.Caret == null && (tail != 0 || growth >= 0 && prefix < (_id == Guid.Empty ? before.Text.Length : _start)))
        {
            End();
            return;
        }
        if (_id != Guid.Empty && (prefix < _start || oldEnd != _end)) End();
        if (_id == Guid.Empty)
        {
            if (end == prefix) return;
            _id = Guid.NewGuid();
            _start = prefix;
            _sequence = 0;
        }
        _end = end;
        if (quiet && !during.HasActivity) FindEarly(next);
        var current = next.Text[_start..end];
        var runes = current.EnumerateRunes().ToArray();
        if (runes.Length > TypingMessage.Limit)
        {
            End();
            _id = Guid.NewGuid();
            _sequence = 0;
            _pending = string.Concat(runes.Skip(TypingMessage.Limit).TakeLast(TypingMessage.Limit).Select(r => r.ToString()));
            _start = end - _pending.Length;
        }
        else _pending = current;
        // Enter may have committed the IME composition. Publish that replacement before ending.
        _endAfterUpdate = enter && next.SingleLine;
    }

    public TypingMessage? Next(long now)
    {
        Idle(now);
        if (now - _lastObservation >= 8000) _before = null;
        if (now - _sentAt < 125) return null;
        if (_ending != Guid.Empty)
        {
            var id = _ending;
            _ending = Guid.Empty;
            _sentAt = now;
            return new(id, uint.MaxValue, "", true);
        }
        if (_deferred || _pending is not { } text) return null;
        _pending = null;
        _sentAt = now;
        var message = new TypingMessage(_id, ++_sequence, text);
        if (_endAfterUpdate) Forget();
        return message;
    }

    /// <summary>The keys that added no letter since the first reading had added theirs before it. When the numbers do not fit,
    /// nothing is added: text that was there already is never sent.</summary>
    private bool FindEarly(TypingSnapshot next)
    {
        if (_early == 0) return false;
        var missing = _early + _typed - (next.Text.EnumerateRunes().Count() - _firstLength);
        var found = missing > 0 && missing <= _early && missing <= _start && Plain(next.Text.AsSpan(_start - missing, _end - _start + missing));
        if (found) _start -= missing;
        _early = 0;
        return found;
    }

    // An input method turns several keys into one character, so its keys say nothing about the letters.
    private static bool Plain(ReadOnlySpan<char> text)
    {
        foreach (var c in text)
            if (c < ' ' || c >= '\u2E80') return false;
        return true;
    }

    private void End()
    {
        if (_id != Guid.Empty && _sequence > 0) _ending = _id;
        Forget();
    }

    /// <summary>After Enter the other screen keeps the line until it fades by itself, so its last word can still be read.</summary>
    private void Finish()
    {
        if (_pending != null) _endAfterUpdate = true;
        else Forget();
    }

    private void Forget()
    {
        _early = 0;
        _id = Guid.Empty;
        _pending = null;
        _endAfterUpdate = false;
    }

    private void ForgetPresses() => (_presses, _borrowed) = (0, 0);

    private void Idle(long now)
    {
        if (_keyAt == 0 || now - _keyAt < 8000) return;
        ResetBaseline();
    }

    private void ResetBaseline()
    {
        End();
        _before = null;
        _deferred = false;
        _keyAt = 0;
        ForgetPresses();
    }

    public void Reset()
    {
        ResetBaseline();
        _ending = Guid.Empty;
        _quarantineUntil = 0;
    }
}

internal sealed class TypingBackoff
{
    private readonly Dictionary<int, (int Count, long Until)> _failures = new();
    public bool Blocked(int process, long now) => _failures.TryGetValue(process, out var item) && item.Until > now;
    public void Success(int process) => _failures.Remove(process);
    public void Timeout(int process, long now)
    {
        if (_failures.Count >= 128 && !_failures.ContainsKey(process)) _failures.Clear();
        var (count, until) = _failures.GetValueOrDefault(process);
        count = until != 0 && until <= now ? 1 : count + 1;
        _failures[process] = (count, count >= 3 ? now + 60_000 : 0);
    }
}
