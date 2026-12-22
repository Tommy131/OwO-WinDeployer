using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;

namespace OwOWinDeployer.App.Views.Pet;

public enum FrameRate
{
    Off,
    /// <summary>Twice a second, for poses that do not move.</summary>
    Slow,
    /// <summary>15 per second, for the breathing of a sleeper.</summary>
    Gentle,
    /// <summary>30 per second, for the eyes and other small things.</summary>
    Calm,
    /// <summary>Every frame of the display, for quick movement.</summary>
    Full,
}

/// <summary>Calls back with the milliseconds since the last call, as often as the current movement needs.</summary>
public sealed class FrameLoop
{
    private readonly Action<double> _frame;
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private readonly Stopwatch _clock = new();
    private FrameRate _rate;

    public FrameLoop(Action<double> frame)
    {
        _frame = frame;
        _timer.Tick += (_, _) => Next();
    }

    public FrameRate Rate
    {
        get => _rate;
        set
        {
            if (value == _rate) return;
            if (_rate == FrameRate.Full) CompositionTarget.Rendering -= OnRendering;
            _timer.Stop();
            if (_rate == FrameRate.Off) _clock.Restart();
            _rate = value;
            if (value == FrameRate.Full) CompositionTarget.Rendering += OnRendering;
            else if (value != FrameRate.Off) { _timer.Interval = TimeSpan.FromMilliseconds(value switch { FrameRate.Calm => 33, FrameRate.Gentle => 66, _ => 500 }); _timer.Start(); }
        }
    }

    private void OnRendering(object? sender, EventArgs e) => Next();

    private void Next()
    {
        var ms = _clock.Elapsed.TotalMilliseconds;
        if (ms < 4) return;   // WPF can raise Rendering more than once for a frame
        _clock.Restart();
        _frame(ms);
    }
}
