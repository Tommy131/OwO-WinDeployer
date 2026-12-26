using System.Windows.Threading;
using OwOWinDeployer.App.Services;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>A stretch of the text that is shown in one way.</summary>
public sealed record TextPiece(string Text, TextPieceKind Kind);
public enum TextPieceKind { Right, Wrong, Next, Ahead }

/// <summary>打字测速: type the shown text; speed and accuracy are live. The best result per language is remembered.</summary>
public sealed class TypingTestViewModel : LocalizedObject
{
    private static readonly int[] Seconds = { 30, 60, 120 };
    private readonly DispatcherTimer _tick;
    private readonly Random _random = new();
    private TypingTest _test = null!;

    /// <summary>Raised with the finished result, e.g. "62 WPM".</summary>
    public event Action<string>? Finished;

    public TypingTestViewModel()
    {
        var saved = SettingsStore.Load();
        _language = saved.TypingLanguage is { } lang && TypingTexts.Languages.Contains(lang)
            ? lang
            : TypingTexts.Languages.Contains(Localizer.Current) ? Localizer.Current : "en";
        _limit = saved.TypingDuration is { } dur ? Math.Clamp(dur, 0, Seconds.Length - 1) : 1;
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _tick.Tick += (_, _) => { if (_test.Expire(DateTime.UtcNow)) End(); RaiseScore(); };
        RestartCommand = new RelayCommand(_ => Restart());
        Restart();
    }

    public RelayCommand RestartCommand { get; }

    private string _language;
    public int LanguageIndex
    {
        get => _language switch { "zh" => 0, "en" => 1, _ => 2 };
        set
        {
            var language = value switch { 0 => "zh", 1 => "en", _ => "de" };
            if (!Set(ref _language, language)) return;
            var s = SettingsStore.Load();
            s.TypingLanguage = language;
            SettingsStore.Save(s);
            Restart();
        }
    }

    private int _limit = 1;
    public int LimitIndex
    {
        get => _limit;
        set
        {
            var clamped = Math.Clamp(value, 0, Seconds.Length - 1);
            if (!Set(ref _limit, clamped)) return;
            var s = SettingsStore.Load();
            s.TypingDuration = clamped;
            SettingsStore.Save(s);
            Restart();
        }
    }

    private string _input = "";
    /// <summary>The text box. While an input method is composing, the view holds the text back.</summary>
    public string Input
    {
        get => _input;
        set
        {
            if (!Set(ref _input, value)) return;
            var now = DateTime.UtcNow;
            _test.Type(value, now);
            if (_test.IsOver) End(); else if (_test.IsRunning) _tick.Start();
            RaiseText();
            RaiseScore();
        }
    }

    public bool IsOver => _test.IsOver;
    public bool CanType => !_test.IsOver;
    public string TimeText => $"{Math.Ceiling(_test.Left(DateTime.UtcNow).TotalSeconds):0} s";
    public string SpeedText => $"{_test.Speed(DateTime.UtcNow):0}";
    public string UnitText => Unit(_language);
    public string AccuracyText => $"{_test.Accuracy * 100:0}%";
    public string BestText => Best is { } best ? $"{best:0}" : "–";
    private string BestKey => $"{_language}:{Seconds[_limit]}";
    private double? Best
    {
        get
        {
            var map = SettingsStore.Load().TypingBest;
            if (map.TryGetValue(BestKey, out var best)) return best;
            return _limit == 1 && map.TryGetValue(_language, out var legacy) ? legacy : null;
        }
    }

    private string _result = "";
    public string Result { get => _result; private set => Set(ref _result, value); }

    /// <summary>A window of the text around the current place, so that long texts stay readable.</summary>
    public IReadOnlyList<TextPiece> Pieces
    {
        get
        {
            var width = TypingUnits.CountsCharacters(_language) ? 110 : 230;
            var start = Math.Max(0, (_test.Input.Length - width / 3) / 20 * 20);
            var end = Math.Min(_test.Text.Length, start + width);
            var pieces = new List<TextPiece>();
            for (var i = start; i < end; i++)
            {
                var kind = i < _test.Input.Length ? _test.IsRight(i) ? TextPieceKind.Right : TextPieceKind.Wrong : i == _test.Input.Length ? TextPieceKind.Next : TextPieceKind.Ahead;
                if (pieces.Count > 0 && pieces[^1].Kind == kind) pieces[^1] = pieces[^1] with { Text = pieces[^1].Text + _test.Text[i] };
                else pieces.Add(new TextPiece(_test.Text[i].ToString(), kind));
            }
            return pieces;
        }
    }

    public static string Unit(string language) => Localizer.T(TypingUnits.CountsCharacters(language) ? "typing.unit.characters" : "typing.unit.words");

    public void Restart()
    {
        _tick.Stop();
        var limit = TimeSpan.FromSeconds(Seconds[_limit]);
        _test = new TypingTest(TypingTexts.Compose(_language, limit, _random), _language, limit);
        _input = "";
        Result = "";
        OnPropertyChanged(string.Empty);
    }

    private void End()
    {
        _tick.Stop();
        if (Result.Length > 0) return;
        var speed = _test.Speed(DateTime.UtcNow);
        var record = Best is { } best && speed > best;
        if (speed > (Best ?? 0))
        {
            var s = SettingsStore.Load();
            s.TypingBest[BestKey] = Math.Round(speed, 1);
            SettingsStore.Save(s);
        }
        var text = $"{speed:0} {UnitText}";
        Result = Localizer.Format(record ? "typing.resultRecord" : "typing.result", text, AccuracyText);
        OnPropertyChanged(nameof(IsOver));
        OnPropertyChanged(nameof(CanType));
        OnPropertyChanged(nameof(BestText));
        Finished?.Invoke(text);
        // After the line about the speed, so that the pet's thanks for the task is not spoken over.
        AppEvents.Report(AppEvent.TypingTestFinished);
    }

    private void RaiseText() => OnPropertyChanged(nameof(Pieces));

    private void RaiseScore()
    {
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(SpeedText));
        OnPropertyChanged(nameof(AccuracyText));
    }
}
