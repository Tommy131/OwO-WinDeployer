namespace OwOWinDeployer.App.Views.Pet;

public enum PetMood { Idle, Typing, Excited, Asleep }

/// <summary>Decides from the rhythm of the key presses how the pet feels. Holds times only.</summary>
public sealed class TypingPace
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1.5), Window = TimeSpan.FromSeconds(3), SleepAfter = TimeSpan.FromSeconds(60);
    /// <summary>About 70 words per minute.</summary>
    private const int ExcitedTaps = 18;

    private readonly Queue<DateTime> _recent = new();
    private DateTime _last;

    public TypingPace(DateTime now) => _last = now - Pause;

    public void Tap(DateTime now)
    {
        _last = now;
        _recent.Enqueue(now);
        Trim(now);
    }

    public PetMood At(DateTime now)
    {
        Trim(now);
        if (now - _last >= SleepAfter) return PetMood.Asleep;
        if (now - _last >= Pause) return PetMood.Idle;
        return _recent.Count >= ExcitedTaps ? PetMood.Excited : PetMood.Typing;
    }

    private void Trim(DateTime now) { while (_recent.Count > 0 && now - _recent.Peek() > Window) _recent.Dequeue(); }
}
