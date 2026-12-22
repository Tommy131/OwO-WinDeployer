using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>How the owl takes a click. The names are also the groups of its lines (<c>pet.say.&lt;name&gt;.1…</c>).</summary>
public enum Poke { Hello, Giggle, Annoyed, Dizzy, Wake, Busy, Forgive }

/// <summary>Turns the rhythm of the clicks into a reaction: a single click is a greeting, a series first tickles,
/// then annoys, and in the end makes the owl dizzy. It calms down when left alone.</summary>
public sealed class PokeRhythm
{
    private static readonly TimeSpan SeriesGap = TimeSpan.FromSeconds(1.6), DizzyFor = TimeSpan.FromSeconds(4);
    public const int GiggleFrom = 3, AnnoyedFrom = 7, DizzyAt = 13;

    private DateTime _last = DateTime.MinValue, _dizzyUntil = DateTime.MinValue;
    private int _series;
    private bool _wasAnnoyed;

    /// <summary>Null while the owl is too dizzy to react.</summary>
    public Poke? At(DateTime now, PetMood mood)
    {
        if (now < _dizzyUntil) return null;
        _series = now - _last <= SeriesGap ? _series + 1 : 1;
        _last = now;

        if (_series >= DizzyAt)
        {
            (_series, _wasAnnoyed, _dizzyUntil) = (0, true, now + DizzyFor);
            return Poke.Dizzy;
        }
        if (_series >= AnnoyedFrom) { _wasAnnoyed = true; return Poke.Annoyed; }
        if (_series >= GiggleFrom) return Poke.Giggle;
        if (mood == PetMood.Asleep) return Poke.Wake;
        if (_wasAnnoyed && _series == 1) { _wasAnnoyed = false; return Poke.Forgive; }
        return mood is PetMood.Typing or PetMood.Excited ? Poke.Busy : Poke.Hello;
    }
}

/// <summary>Picks what the owl says. Adding a line means adding the next number to the language files.</summary>
public sealed class PetLines(Random random)
{
    private string _last = "";

    /// <summary>A line of the group in the current language, never the same twice in a row.</summary>
    public string Pick(string group)
    {
        var count = 0;
        while (Localizer.Has($"pet.say.{group}.{count + 1}")) count++;
        if (count == 0) return "";
        string key;
        do key = $"pet.say.{group}.{random.Next(count) + 1}"; while (count > 1 && key == _last);
        _last = key;
        return Localizer.T(key);
    }

    /// <summary>A greeting sometimes refers to the situation.</summary>
    public string Greeting(DateTime local, bool capsLock)
    {
        if (capsLock && random.Next(2) == 0) return Pick("caps");
        if ((local.Hour is >= 23 or < 5) && random.Next(2) == 0) return Pick("night");
        return Pick("hello");
    }
}
