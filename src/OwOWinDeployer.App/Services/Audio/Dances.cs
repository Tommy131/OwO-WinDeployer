namespace OwOWinDeployer.App.Services.Audio;

/// <summary>A way of dancing. What each looks like is up to whoever shows it.</summary>
public enum DanceMove { Nod, Rock, ArmsUp, Clap, Step, Bounce, BangHead, PumpFists, Float, Listen, Remember, HoldHeart, HugItself, LookDown }

/// <summary>One dance and the mood it is danced in.</summary>
public readonly record struct Dance(DanceMove Move, MusicMood Mood);

/// <summary>Which dances go with which music. Neighbouring kinds of music share most of theirs, so that the pet can go
/// on with what it is doing when the judgement of the music changes a little.</summary>
public static class Dances
{
    private static readonly DanceMove[]
        Gentle = { DanceMove.Rock, DanceMove.Nod },
        Lively = { DanceMove.Nod, DanceMove.ArmsUp, DanceMove.Step, DanceMove.Clap, DanceMove.Rock },
        Big = { DanceMove.Bounce, DanceMove.ArmsUp, DanceMove.Clap, DanceMove.Step },
        Happy = { DanceMove.Clap, DanceMove.ArmsUp, DanceMove.Rock, DanceMove.Step, DanceMove.Bounce },
        Wild = { DanceMove.PumpFists, DanceMove.BangHead, DanceMove.Bounce },
        Calm = { DanceMove.Float, DanceMove.Listen },
        Tender = { DanceMove.Remember, DanceMove.HoldHeart },
        Sad = { DanceMove.HugItself, DanceMove.LookDown };

    public static IReadOnlyList<DanceMove> For(MusicMood mood, int level, SongSection section = SongSection.Verse) => mood switch
    {
        MusicMood.Calm => Calm,
        MusicMood.Tender => Tender,
        MusicMood.Sad => Sad,
        _ when section == SongSection.Quiet => Gentle,
        MusicMood.Wild => Wild,
        MusicMood.Happy => section == SongSection.Chorus || level == 2 ? Big : Happy,
        _ => level == 0 ? Gentle : section == SongSection.Chorus || level == 2 ? Big : Lively,
    };

    /// <summary>Slow music is danced at half the speed.</summary>
    public static bool IsSlow(MusicMood mood) => mood is MusicMood.Calm or MusicMood.Tender or MusicMood.Sad;

    /// <summary>How far a dance is from sorrow: 0 sad, 1 quiet, 2 swaying along, 3 lively.</summary>
    public static int Height(Dance dance)
        => dance.Mood == MusicMood.Sad ? 0 : IsSlow(dance.Mood) ? 1 : dance.Move is DanceMove.Nod or DanceMove.Rock ? 2 : 3;

    /// <summary>What to dance after <paramref name="from"/> on the way to <paramref name="to"/>. Neighbours follow each
    /// other directly; otherwise one dance in between comes first, so that no song makes it cry in the middle of a jump.</summary>
    public static Dance Towards(Dance from, Dance to) => (Height(to) - Height(from)) switch
    {
        > 1 => Between(Height(from) + 1),
        < -1 => Between(Height(from) - 1),
        _ => to,
    };

    /// <summary>With closed eyes, or nodding with a plain face: neither says yet how it will go on.</summary>
    private static Dance Between(int height) => height == 1 ? new(DanceMove.Remember, MusicMood.Tender) : new(DanceMove.Nod, MusicMood.Unknown);

    /// <summary>The one that follows <paramref name="move"/>; the first when it is not one of them.</summary>
    public static DanceMove After(this IReadOnlyList<DanceMove> dances, DanceMove move)
    {
        for (var i = 0; i < dances.Count; i++) if (dances[i] == move) return dances[(i + 1) % dances.Count];
        return dances[0];
    }
}
