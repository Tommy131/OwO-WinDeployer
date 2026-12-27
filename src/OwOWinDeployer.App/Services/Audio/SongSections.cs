namespace OwOWinDeployer.App.Services.Audio;

/// <summary><c>Verse</c> is also what counts while it is unsure.</summary>
public enum SongSection { Verse, Chorus, Quiet }

/// <summary>Finds where a song changes gear, from one number per look: how loud, dense and bright it just was, in
/// decibel-like units. Sections are told apart by comparing them with the others of the same song.</summary>
public sealed class SongSections
{
    /// <summary>A section lasts at least this long, so that nothing flickers.</summary>
    public const double Shortest = 8;
    private const double Change = 2.5, Lasting = 2.5, Settle = 4, QuietBelow = 11, ChorusWithin = 2, ChorusAbove = 3;

    private double _from, _since = double.NaN, _level, _loudest, _softest, _sum;
    private int _count, _sign;

    public SongSection Current { get; private set; }

    public void Reset() => (_since, _count, _sign, Current) = (double.NaN, 0, 0, SongSection.Verse);

    /// <param name="now">Seconds on a clock that never goes back.</param>
    public SongSection Hear(double now, double intensity)
    {
        if (double.IsNaN(_since))
        {
            (_since, _from, _level, _count, _sign) = (now, now, intensity, 0, 0);
            (_loudest, _softest) = (double.NegativeInfinity, double.PositiveInfinity);
            return Current;
        }
        var away = intensity - _level;
        // The beginning is often still growing; follow it closely.
        if (now - _from < Settle) { _level += away * 0.4; return Current; }
        var sign = Math.Abs(away) > Change ? Math.Sign(away) : 0;
        // Still climbing or falling: wait until it is clear where to.
        if (sign == 0 || sign != _sign || _count > 0 && Math.Abs(intensity - _sum / _count) > Change) (_sign, _count, _sum) = (sign, 0, 0);
        if (sign == 0) { _level += away * 0.05; return Current; }   // a slow rise or fall is no new section
        _sum += intensity;
        _count++;
        var began = now - Lasting;
        if (_count * 0.5 < Lasting || began - _since < Shortest) return Current;
        (_loudest, _softest) = (Math.Max(_loudest, _level), Math.Min(_softest, _level));
        _level = _sum / _count;
        (_loudest, _softest) = (Math.Max(_loudest, _level), Math.Min(_softest, _level));
        Current = _level <= _loudest - QuietBelow ? SongSection.Quiet
            : _level >= _loudest - ChorusWithin && _level >= _softest + ChorusAbove ? SongSection.Chorus
            : SongSection.Verse;
        (_since, _from, _sign, _count) = (began, now - Settle + 1, 0, 0);
        return Current;
    }
}
