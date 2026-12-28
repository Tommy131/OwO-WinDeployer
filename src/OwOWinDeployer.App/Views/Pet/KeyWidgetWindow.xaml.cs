using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using OwOWinDeployer.App.Behaviors;
using OwOWinDeployer.App.Services.Audio;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Services.Sys;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>The floating keyboard widget: lock-key indicators and the pet that types along. It listens to the
/// keyboard when visible and running, and never takes the focus from the program being typed in.</summary>
public partial class KeyWidgetWindow : Window, ITreatTaker
{
    /// <summary>The user clicked the close button; the owner turns the setting off.</summary>
    public event Action? CloseRequested;

    /// <summary>The user right-clicked the widget; the owner shows the panel.</summary>
    public event Action? PanelRequested;
    public event Action? TypingTestRequested;

    private readonly TypingMeter _meter = new();
    private readonly DispatcherTimer _showSpeed;
    private readonly KeyboardMonitor _keyboard = KeyboardMonitor.Widget;
    private readonly MusicEar _ear = MusicEar.Shared;
    private readonly DispatcherTimer _hideKeys, _hideTools, _hideToolsAfterTouch;
    private bool _paused, _failed;
    private Point? _pressedAt;   // pointer position in the window when the button went down
    private bool _dragging, _onPet;
    private bool _byFinger, _stroking;
    private DateTime _pressedSince;
    private Vector _toMiddle;    // from the pointer to the middle of the window, in screen pixels

    public KeyWidgetWindow()
    {
        InitializeComponent();
        Buddy.Lines.Names = () => (_care.Household.UserName, _care.DisplayName(Buddy.Design));
        _hideKeys = OneShot(1200, () => KeyChip.Visibility = Visibility.Collapsed);
        // The gap between the pet and the buttons is see-through and does not count as "over the window".
        _hideTools = OneShot(700, () => Tools.Visibility = Visibility.Collapsed);
        _hideToolsAfterTouch = OneShot(5000, () => Tools.Visibility = Visibility.Collapsed);

        _showSpeed = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _showSpeed.Tick += (_, _) => { ShowSpeed(); Listen(); HearSong(); SpendTime(); Dawn(); SendToBed(); };
        SpeedChip.MouseLeftButtonDown += (_, e) => { e.Handled = true; TypingTestRequested?.Invoke(); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; PanelRequested?.Invoke(); };
        _keyboard.Tapped += OnTap;
        _keyboard.Released += Buddy.Release;
        _keyboard.LocksChanged += OnLocks;
        Buddy.MayLeave = () => SettingsStore.Load().KeyWidgetTrips && UserPresence.MayDisturb;
        Buddy.MayCarryAcross = () => _care.Following is { MovePeerName: not null, MoveProblem: null };
        Buddy.Music = now => ListenTogether.Hear(now, _ear.LocalAt(now), _ear.Player, _ear.IsSounding);
        Buddy.Hears = () => _ear.IsOn || ListenTogether.CanHearRemote;
        Buddy.NewSong = _ear.NewSong;
        Buddy.IsBedtime = () => Bedtime.IsNow;
        Buddy.MayTalk = () => UserPresence.MayDisturb;
        Buddy.Dream = () => _care.Dream(DateTime.UtcNow, Night()) is { } dream ? Localizer.Format("pets.dream.bubble", PetStatus.Phrase("dream", dream)) : null;
        Buddy.Feelings = () => _care.Feelings(Buddy.Design.Id, DateTime.UtcNow);
        Buddy.Bond = () => _care.Stage(Buddy.Design.Id);
        Buddy.Need = () => _care.Need;
        Buddy.Whirled = () => _care.Whirl(DateTime.UtcNow, Today);
        Buddy.Felt += OnFelt;
        Buddy.Practised += habit => _care.Practise(habit, DateTime.UtcNow, Today);
        _care.Bonded += Buddy.Show;
        _care.LeveledUp += Buddy.LevelUp;
        Buddy.Carry += by => { var at = DesktopWindow.Bounds(this); DesktopWindow.MoveMiddleTo(this, at.TopLeft + new Vector(at.Width / 2, at.Height / 2) + by); };
        Buddy.Leaving += GoOut;
        Buddy.Recalled += reason => _trip?.CallHome(reason);
        PauseButton.Click += (_, _) => TogglePause();
        PinButton.Click += (_, _) => SetPinned(!Topmost);
        CloseButton.Click += (_, _) => CloseRequested?.Invoke();
        FollowRecover.Click += (_, _) => PetFollowText.Recover(_care.Following);
        MouseEnter += (_, e) => { _hideTools.Stop(); if (e.StylusDevice == null) _hideToolsAfterTouch.Stop(); KeyChip.Visibility = Visibility.Collapsed; Tools.Visibility = Visibility.Visible; };
        // A lifted finger "leaves" at once; the timer for touch below hides the buttons then.
        MouseLeave += (_, e) => { if (e.StylusDevice == null) _hideTools.Start(); };
        MouseLeftButtonDown += (_, e) =>
        {
            (_pressedAt, _dragging, _onPet) = (e.GetPosition(this), false, Buddy.IsPet(e.OriginalSource));
            (_byFinger, _stroking, _pressedSince) = (e.StylusDevice?.TabletDevice?.Type == TabletDeviceType.Touch, false, DateTime.UtcNow);
            CaptureMouse();
        };
        MouseMove += OnDrag;
        MouseLeftButtonUp += (_, _) =>
        {
            // A finger that stroked or rested long did something else than click.
            var click = _pressedAt != null && !_dragging && !_stroking && _onPet && !(_byFinger && DateTime.UtcNow - _pressedSince >= TouchGestures.LongAfter);
            EndDrag();
            if (click) Buddy.Click();
        };
        // A finger has no hover: a touch brings the buttons, and they stay long enough to be pressed.
        PreviewTouchDown += (_, _) => { _hideTools.Stop(); Tools.Visibility = Visibility.Visible; };
        PreviewTouchUp += (_, _) => { _hideToolsAfterTouch.Stop(); _hideToolsAfterTouch.Start(); };
        // Otherwise Windows waits to see whether a drag is a flick, or a press is a right click.
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        LostMouseCapture += (_, _) => EndDrag();

        Topmost = SettingsStore.Load().KeyWidgetPinned;
        ShowPinned();
        SourceInitialized += (_, _) => ApplyWindowStyles();
        Loaded += (_, _) => { Place(); UsePendingDrop(); };
        IsVisibleChanged += (_, _) => Watch();
        Buddy.IsVisibleChanged += (_, _) => Listen();
        PetLibrary.Changed += ApplySettings;
        PetLibrary.Watch();
        Localizer.CultureChanged += OnCultureChanged;
        _care.BundleReplaced += ReloadPet;
        _care.SyncCopyChanged += RefreshSyncedPet;
        _care.HomeChanged += FollowChanged;
        _care.Crossing += Cross;
        _care.CrossingStopped += StopCrossing;
        _care.PreparingDeparture += FinishOutingForDeparture;
        Closed += (_, _) =>
        {
            _care.Bonded -= Buddy.Show; _care.LeveledUp -= Buddy.LevelUp;
            _care.BundleReplaced -= ReloadPet; _care.SyncCopyChanged -= RefreshSyncedPet; _care.HomeChanged -= FollowChanged; _care.Crossing -= Cross;
            _care.PreparingDeparture -= FinishOutingForDeparture;
            _care.CrossingStopped -= StopCrossing;
            Localizer.CultureChanged -= OnCultureChanged; PetLibrary.Changed -= ApplySettings;
            _keyboard.Tapped -= OnTap; _keyboard.Released -= Buddy.Release; _keyboard.LocksChanged -= OnLocks;
            _keyboard.Stop(); _ear.SetPetListening(canDance: false, localSound: false); EndTrip(); _crossing?.Close();
            _hideKeys.Stop(); _hideTools.Stop(); _hideToolsAfterTouch.Stop(); _showSpeed.Stop();
        };
        ApplySettings();
    }

    /// <summary>Re-read the settings the user can change while the widget is on screen.</summary>
    public void ApplySettings()
    {
        var s = SettingsStore.Load();
        var design = PetLibrary.Get(_care.PendingKeyWidgetPet ?? s.KeyWidgetPet);
        if (!ReferenceEquals(design, Buddy.Design)) { EndTrip(); Buddy.PutDown(); Buddy.Design = design; }
        if (s.KeyWidgetShowPet && _care.CanCare && _here != design.Id)
        {
            _here = design.Id;
            // The two may only just have changed places on the screen.
            if (_care.Welcome(design, DateTime.UtcNow, Today) is { } friend)
                Dispatcher.BeginInvoke(() => Buddy.Tell(Localizer.Format("pet.introduce", PetLibrary.Get(friend).Name)), DispatcherPriority.ApplicationIdle);
        }
        ShowHome(s);
        if (!s.KeyWidgetShowPet || !s.KeyWidgetTrips) EndTrip();
        if (!s.KeyWidgetShowPet) StopCrossing();
        // Beside the pet there is room for the buttons; without it they take the row above.
        TopRow.Height = s.KeyWidgetShowPet ? 46 : 32;
        Tools.Orientation = s.KeyWidgetShowPet ? Orientation.Vertical : Orientation.Horizontal;
        Tools.HorizontalAlignment = s.KeyWidgetShowPet ? HorizontalAlignment.Right : HorizontalAlignment.Center;
        Tools.Margin = new Thickness(0, s.KeyWidgetShowPet ? 58 : 0, 0, 0);
        SpeedChip.Visibility = s.KeyWidgetShowSpeed ? Visibility.Visible : Visibility.Collapsed;
        Zoom.ScaleX = Zoom.ScaleY = Math.Clamp(s.KeyWidgetScale, 0.5, 2);
        _keyboard.IncludeLabels = s.KeyWidgetShowKeys;
        if (!s.KeyWidgetShowKeys || !s.KeyWidgetListenKeys) { KeyText.Text = ""; KeyChip.Visibility = Visibility.Collapsed; }
        Watch();
        ApplyWindowStyles();
        if (IsLoaded && IsVisible) Dispatcher.BeginInvoke(() => { UsePendingDrop(); ClampToScreen(); }, DispatcherPriority.Loaded);
    }

    // ── looking after the pet ────────────────────────────────────────────────
    private static readonly TimeSpan AtWork = TimeSpan.FromMinutes(3);
    private readonly PetCare _care = PetCare.Shared;
    private string? _here;       // the pet that has been welcomed
    private DateTime _spentAt;
    private PetTripWindow? _crossing;

    internal bool CanReceivePet => IsVisible && !_paused && SettingsStore.Load().KeyWidgetShowPet;
    internal PetTravelState TravelState => Buddy.TravelState;
    internal bool IsCarryingPet => Buddy.IsLifted;
    internal static event Action<bool>? CarryLiftChanged;

    private void ReloadPet()
    {
        EndTrip();
        _crossing?.Close();
        _here = _heard = _enjoyed = null;
        Buddy.Rekindle(PetLibrary.Get(_care.PendingKeyWidgetPet ?? SettingsStore.Load().KeyWidgetPet));
    }

    private void RefreshSyncedPet()
    {
        var settings = SettingsStore.Load();
        if (!ReferenceEquals(PetLibrary.Get(_care.PendingKeyWidgetPet ?? settings.KeyWidgetPet), Buddy.Design)) ApplySettings();
        else FollowChanged();
    }

    private void FollowChanged()
    {
        var settings = SettingsStore.Load();
        if (_care.CanCare && settings.KeyWidgetShowPet && _here != Buddy.Design.Id) ApplySettings();
        else
        {
            ShowHome(settings);
            ShowLocks();
            Listen();
        }
    }

    private void ShowHome(AppSettings settings)
    {
        var ours = _care.Following?.Owns ?? _care.CanCare;
        if (!ours) _carryingAway = false;
        Buddy.Visibility = settings.KeyWidgetShowPet && ours
            ? _crossing == null && !_carryingAway && !_care.ArrivalAwaited ? Visibility.Visible : Visibility.Hidden
            : Visibility.Collapsed;
        Buddy.IsHitTestVisible = _care.CanCare && _crossing == null && !_care.ArrivalAwaited;
        FollowText.Text = PetFollowText.Status(_care.Following);
        FollowRecover.Visibility = _care.Following?.CanRecover == true ? Visibility.Visible : Visibility.Collapsed;
        FollowChip.Visibility = settings.KeyWidgetShowPet && FollowText.Text.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!ours) EndTrip();
    }

    private void Cross(PetCrossing direction)
    {
        var settings = SettingsStore.Load();
        if (direction == PetCrossing.Depart && _care.CrossingMove?.Explicit == true) _care.CrossingThought("thoughtLeaving");
        var from = direction == PetCrossing.Depart ? _departingFrom : null;
        _departingFrom = null;
        if (!_care.AnimateFollow() || !AnimateCrossing(SystemParameters.ClientAreaAnimation, IsVisible, settings.KeyWidgetShowPet, _paused)) return;
        _crossing?.Close();
        EndTrip();
        Buddy.Visibility = Visibility.Hidden;
        UpdateLayout();
        var feet = from ?? Buddy.FeetOnScreen;
        var area = DesktopWindow.WorkArea(this);
        var monitor = DesktopWindow.Monitors().FirstOrDefault(m => m.Work == area);
        var trip = _crossing = new PetTripWindow(Buddy.Design, Trip.Walk, Math.Clamp(settings.KeyWidgetScale, 0.5, 2),
            DesktopWindow.ScaleOf(this), () => direction == PetCrossing.Depart ? feet : Buddy.FeetOnScreen,
            area, Buddy.Lines, clickThrough: settings.KeyWidgetClickThrough)
        {
            Crossing = direction,
            Move = _care.CrossingMove,
            Narrate = settings.KeyWidgetTripNarration,
            CrossingSide = _care.CrossingSide,
            CrossingMonitor = monitor?.Bounds ?? area,
            WakeForDeparture = direction == PetCrossing.Depart && _departureState is PetTravelState.Dozing or PetTravelState.Asleep,
        };
        trip.Closed += (_, _) =>
        {
            _crossing = null;
            ShowHome(SettingsStore.Load());
            if (direction == PetCrossing.Depart) _care.Departing(false);
        };
        if (direction == PetCrossing.Depart) _care.Departing(true);
        trip.Show();
    }

    private void StopCrossing() => _crossing?.Close();

    internal static bool AnimateCrossing(bool systemAnimations, bool visible, bool showPet, bool paused) =>
        systemAnimations && visible && showPet && !paused;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    /// <summary>Only time that the user spends here makes hungry, not a computer that merely runs.</summary>
    private void SpendTime()
    {
        var now = DateTime.UtcNow;
        var passed = now - _spentAt;
        _spentAt = now;
        // A long gap was no time together: the computer slept, or the widget was hidden.
        if (!_care.CanCare || passed > TimeSpan.FromSeconds(5) || passed < TimeSpan.Zero || !SettingsStore.Load().KeyWidgetShowPet || Bedtime.IsNow || UserPresence.Idle > AtWork) return;
        _care.Spend(passed, now, Today);
        Admire(now);
        Remind(now);
    }

    /// <summary>The morning on which the night of this bedtime ends.</summary>
    private static DateOnly Night()
    {
        var s = SettingsStore.Load();
        return PetDreams.MorningOf(DateTime.Now, s.KeyWidgetBedtimeFrom, s.KeyWidgetBedtimeTo);
    }

    private void Dawn()
    {
        if (_care.HasDreamt) _care.Dawn(DateTime.UtcNow, Bedtime.IsNow ? Night() : null);
    }

    /// <summary>Still at the computer well into the night. The one time the pet disturbs at bedtime, and only when asked to.</summary>
    private void SendToBed()
    {
        var s = SettingsStore.Load();
        var utc = DateTime.UtcNow;
        if (!s.KeyWidgetBedtimeWake || !s.KeyWidgetShowPet || !NightWatch.NagDue(_care.Household.Nights, utc) || !Bedtime.IsNow || !UserPresence.MayDisturb || UserPresence.Idle > AtWork) return;
        if (Buddy.Rouse(mayFly: s.KeyWidgetTrips)) _care.Nagged(utc);
    }

    public bool CanMuteTonight => _care.CanCare && SettingsStore.Load() is { KeyWidgetBedtimeWake: true, KeyWidgetShowPet: true } && Bedtime.IsNow && NightWatch.CanMute(_care.Household.Nights, DateTime.UtcNow);
    public void MuteTonight() => _care.MuteNight(DateTime.UtcNow);

    private void OnFelt(BondCause cause)
    {
        var now = DateTime.UtcNow;
        switch (cause)
        {
            case BondCause.Stroke: _care.Stroke(now, Today); break;
            case BondCause.Greet: _care.Greet(now, Today); break;
            case BondCause.Carry: _care.Carry(now, Today); break;
            case BondCause.Woken: _care.Rouse(now, Today); break;
            default: _care.Annoy(cause, now, Today); break;
        }
    }

    // ── fast typing ──
    /// <summary>Not for a short burst, and not all the time.</summary>
    private static readonly TimeSpan FastFor = TimeSpan.FromSeconds(5), AdmirePause = TimeSpan.FromMinutes(12);
    /// <summary>So long it can follow fast typing before its head spins.</summary>
    private static readonly TimeSpan StrainedFor = TimeSpan.FromSeconds(20), FaintPause = TimeSpan.FromMinutes(25);
    private DateTime? _fastSince;
    private DateTime _nextAdmire, _nextFaint;
    private double _fastest;

    private void Admire(DateTime now)
    {
        if (_meter.PerMinute(now) is not { } speed || speed < PetCare.FastTyping) { (_fastSince, _fastest) = (null, 0); return; }
        _fastSince ??= now;
        _fastest = Math.Max(_fastest, speed);
        if (now - _fastSince < FastFor) return;
        if ((_fastest >= PetCare.DizzyingTyping || now - _fastSince >= StrainedFor) && now >= _nextFaint && Buddy.CanWatch)
        {
            (_nextFaint, _nextAdmire) = (now + FaintPause, now + AdmirePause);
            var (gift, snack) = _care.Faint(_fastest, now, Today);
            Buddy.Faint(PetStatus.Speed(_fastest), gift, snack);
            return;
        }
        if (now < _nextAdmire || !Buddy.Admire(PetStatus.Speed(speed))) return;
        _nextAdmire = now + AdmirePause;
        _care.Admire(_fastest, now, Today);
    }

    // ── reminders ──
    /// <summary>The pet would like something: its name, and what it says. Only when the user has asked for reminders.</summary>
    public event Action<PetDesign, string>? Reminding;
    private DateTime _nextReminder;

    private void Remind(DateTime now)
    {
        var s = SettingsStore.Load();
        if (!s.KeyWidgetReminders || now < _nextReminder || !UserPresence.MayDisturb || _care.Need is not { } need) return;
        _nextReminder = now.AddMinutes(Math.Clamp(s.KeyWidgetReminderMinutes, 10, 24 * 60));
        Reminding?.Invoke(Buddy.Design, Buddy.Lines.Pick(need.ToString().ToLowerInvariant()));
    }

    /// <summary>Something about the AI quotas. Null while it still tells something else; false when nobody is here to tell it.</summary>
    public bool? Tell(QuotaAlert alert)
    {
        if (!CanTake) return false;
        if (Buddy.IsReporting) return null;
        var act = alert.News switch { QuotaNews.Low => PetActs.Alarm, QuotaNews.Gone => PetActs.Mope, QuotaNews.Back => PetActs.Dance, _ => PetActs.Glance };
        return Buddy.Report(act, alert.Spoken(DateTime.Now).Prepend(alert.Occasion.Length > 0 ? Buddy.Lines.Pick(alert.Occasion) : ""));
    }

    internal bool TryTellConnection(string words) => CanTake && !Buddy.IsReporting && Buddy.Report(PetActs.Glance, [words]);

    public bool CanTake => _care.CanCare && !_care.ArrivalAwaited && IsVisible && !_paused && SettingsStore.Load().KeyWidgetShowPet && !Bedtime.IsNow && Buddy.CanEat;
    public void Offer(Snack? snack) => Buddy.Offer(snack);
    public Serving Serve(Snack snack)
    {
        if (!CanTake) return Serving.None;
        var result = _care.Feed(snack, DateTime.UtcNow, Today);
        Buddy.Take(snack, result);
        return result;
    }
    public void ServeAt(Snack snack, Point pointer) { if (CanTake && Buddy.Reaches(pointer)) Serve(snack); else Buddy.Offer(null); }

    // ── keyboard ─────────────────────────────────────────────────────────────
    /// <summary>The sound is of interest only to a pet that is there, during something that is not a full-screen game,
    /// and as long as somebody may be watching.</summary>
    private void Listen()
    {
        var s = SettingsStore.Load();
        var canDance = _care.CanCare && IsVisible && Buddy.IsVisible && Buddy.IsLive && !_paused && !Buddy.IsAway
            && s.KeyWidgetShowPet && !Bedtime.IsNow && UserPresence.MayDisturb && UserPresence.Idle < IdlePlan.StillAfter;
        _ear.SetPetListening(canDance, s.KeyWidgetMusic);
    }

    /// <summary>How long it listens at most before it shows that it knows the song: by then the mood is usually clear.</summary>
    private static readonly TimeSpan MoodWait = TimeSpan.FromSeconds(12);
    private string? _enjoyed, _heard;
    private DateTime _heardAt;

    /// <summary>One of its favourites? It is delighted once for each time the song comes up, not again when it is repeated or
    /// goes on after a pause.</summary>
    private void HearSong()
    {
        var id = Buddy.Design.Id;
        _ear.KnowsFavourites = _care.Household.Pets.GetValueOrDefault(id)?.Songs.Count > 0;
        var music = _ear.KnowsFavourites ? _ear.Now : null;
        if (music is not { } now || _ear.Song is not { } song) { Buddy.LovesSong = false; return; }
        if (song != _heard) (_heard, _heardAt, _enjoyed) = (song, DateTime.UtcNow, null);
        Buddy.LovesSong = _care.LikesSong(id, song);
        if (!Buddy.LovesSong) { _enjoyed = null; return; }
        if (_enjoyed == id || now.Mood == MusicMood.Unknown && DateTime.UtcNow - _heardAt < MoodWait || !Buddy.Enjoy(now.Mood)) return;
        _enjoyed = id;
        _care.HearFavourite(song, DateTime.UtcNow, Today);
    }

    private void Watch()
    {
        var settings = SettingsStore.Load();
        var listen = settings.KeyWidgetListenKeys && settings.KeyWidgetNoticeAccepted;
        _keyboard.IncludeLabels = settings.KeyWidgetShowKeys && IsVisible && !_paused;
        if (IsVisible && !_paused && listen) _failed = !_keyboard.Start();
        else
        {
            _keyboard.Stop();
            _failed = false;
            if (!IsVisible || _paused) { Buddy.ReleaseAll(); EndTrip(); StopCrossing(); }
        }
        if (IsVisible && !_paused) _showSpeed.Start(); else _showSpeed.Stop();
        ShowSpeed();
        KeyText.Text = "";
        KeyChip.Visibility = Visibility.Collapsed;
        PauseGlyph.Text = _paused ? "\uE768" : "\uE769";
        var action = Localizer.T(_paused ? "pet.resume" : "pet.pause");
        PauseButton.ToolTip = action;
        AutomationProperties.SetName(PauseButton, action);
        ShowLocks();
        Listen();
    }

    internal bool ShowsTypingPet => IsVisible && Buddy.IsVisible && !_paused && !Buddy.IsAway;
    private int _remoteTap;
    internal void TapFromOtherDevice()
    {
        if (!ShowsTypingPet) return;
        var id = --_remoteTap;
        Buddy.Tap(new KeyTap(id % 2 == 0 ? KeyZone.Left : KeyZone.Right, id, null), remote: true);
        Buddy.Release(id);
    }

    private void OnLocks(LockKeys _) => ShowLocks();

    private void OnTap(KeyTap tap)
    {
        if (!IsVisible || _paused || _care.Following?.KeysGoToPeer() == true) return;
        Buddy.Tap(tap);
        if (tap.IsText)
        {
            _meter.Tap(DateTime.UtcNow);
            if (SettingsStore.Load().KeyWidgetShowPet) _care.Type(DateTime.UtcNow);
        }
        if (tap.Label == null || Tools.IsVisible) return;
        KeyText.Text = tap.Label;
        KeyChip.Visibility = Visibility.Visible;
        _hideKeys.Stop();
        _hideKeys.Start();
    }

    /// <summary>Key presses say nothing about how many Chinese characters come out of an input method, so for Chinese the
    /// widget shows keys per minute; the typing test counts real characters.</summary>
    private void ShowSpeed()
    {
        var speed = _keyboard.IsRunning ? _meter.PerMinute(DateTime.UtcNow) : null;
        var keys = TypingUnits.CountsCharacters(Localizer.Current);
        var unit = Localizer.T(keys ? "typing.unit.keys" : "typing.unit.words");
        SpeedText.Text = speed is { } s ? $"{(keys ? s : s / 5):0} {unit}" : $"– {unit}";
        SpeedChip.ToolTip = Localizer.T("pet.speedTip");
        AutomationProperties.SetName(SpeedText, $"{Localizer.T("pet.showSpeed")}: {SpeedText.Text}");
    }

    public bool IsPaused => _paused;
    public void TogglePause() { _paused = !_paused; Watch(); UsePendingDrop(); }
    public void SendOut() { if (_care.CanCare) Buddy.SendOut(); }
    public void Cheer(string words) { if (_care.CanCare) Buddy.Cheer(words); }

    private void ShowLocks()
    {
        var settings = SettingsStore.Load();
        var listen = settings.KeyWidgetListenKeys && settings.KeyWidgetNoticeAccepted;
        var keysLive = listen && _keyboard.IsRunning;
        var petLive = _care.CanCare && !_paused && (!listen || _keyboard.IsRunning);
        var now = _keyboard.Locks;
        Buddy.CapsLock = keysLive && now.Caps;
        Buddy.IsLive = petLive;
        Buddy.Opacity = petLive ? 1 : 0.55;
        Chip(CapsChip, CapsDot, CapsText, "pet.caps", now.Caps);
        Chip(NumChip, NumDot, NumText, "pet.num", now.Num);
        Chip(ScrollChip, ScrollDot, ScrollText, "pet.scroll", now.Scroll);

        void Chip(Border chip, TextBlock dot, TextBlock text, string key, bool on)
        {
            on &= keysLive;
            dot.Text = keysLive ? on ? "●" : "○" : "–";   // not by colour alone
            chip.SetResourceReference(Border.BackgroundProperty, on ? "AccentBg" : "CardBg");
            chip.SetResourceReference(Border.BorderBrushProperty, on ? "Accent" : "BorderStrong");
            chip.SetResourceReference(TextElement.ForegroundProperty, on ? "Accent" : "TextSecondary");
            var state = Localizer.T(!listen ? "pet.off" : _failed ? "pet.unavailable" : _paused ? "pet.paused" : on ? "pet.on" : "pet.off");
            chip.ToolTip = $"{Localizer.T(key)}: {state}";
            AutomationProperties.SetName(text, (string)chip.ToolTip);
        }
    }

    private void OnCultureChanged() => Dispatcher.BeginInvoke(() => { Watch(); ShowHome(SettingsStore.Load()); });

    // ── trips ────────────────────────────────────────────────────────────────
    private PetTripWindow? _trip;
    private Action<bool>? _landOuting;
    private Point? _departingFrom;
    private PetTravelState _departureState;

    private void GoOut(Trip where)
    {
        Listen();
        var s = SettingsStore.Load();
        _trip = new PetTripWindow(Buddy.Design, where, Math.Clamp(s.KeyWidgetScale, 0.5, 2), DesktopWindow.ScaleOf(this), () => Buddy.FeetOnScreen, DesktopWindow.WorkArea(this), Buddy.Lines, s.KeyWidgetClickThrough);
        var left = DateTime.UtcNow;
        // Only a trip that ends at the desk counts: an aborted one and the farewell never land, and the one at bedtime is no outing.
        _trip.Landed += _landOuting = called =>
        {
            _landOuting = null;
            _trip = null;
            if (where == Trip.Rouse) { Buddy.BackToBed(); Listen(); return; }
            var news = _care.Outing(DateTime.UtcNow - left, DateTime.UtcNow, Today);
            Buddy.ComeHome(welcome: called, news == null ? null : PetStatus.Phrase("outing", news));
            Listen();
        };
        _trip.Show();
    }

    private void FinishOutingForDeparture()
    {
        _departureState = Buddy.TravelState;
        _departingFrom = _trip?.Feet;
        if (_trip == null) return;
        var land = _landOuting;
        EndTrip();
        land?.Invoke(false);
    }

    /// <summary>Back at once, without the flight: the widget is closed, paused or no longer shows the pet.</summary>
    private void EndTrip()
    {
        _trip?.Close();
        _trip = null;
        _landOuting = null;
        Buddy.ComeHome(welcome: false);
    }

    /// <summary>The program closes: the pet leaves in its own way while the keyboard fades. Null when there is nothing to
    /// see or nobody to disturb; otherwise it ends when the pet is gone.</summary>
    public Task? Farewell()
    {
        var s = SettingsStore.Load();
        if (!_care.CanCare || !s.KeyWidgetFarewell || !s.KeyWidgetShowPet || !IsVisible || _paused || !SystemParameters.ClientAreaAnimation || !UserPresence.MayDisturb) return null;
        // From wherever it is, even from a walk.
        var from = _trip?.Feet ?? Buddy.FeetOnScreen;
        _trip?.Close();
        _trip = null;
        _keyboard.Stop();
        _showSpeed.Stop();
        _ear.SetPetListening(canDance: false, localSound: false);
        Buddy.PutDown();
        Buddy.LeaveForGood();
        BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromSeconds(0.9)));

        var gone = new TaskCompletionSource();
        var last = new PetTripWindow(Buddy.Design, Trip.FlyOff, Math.Clamp(s.KeyWidgetScale, 0.5, 2), DesktopWindow.ScaleOf(this), () => from, DesktopWindow.WorkArea(this), Buddy.Lines, clickThrough: false)
        {
            Farewell = Bedtime.IsNow ? Services.Pets.Farewell.Asleep : Buddy.Design.Farewell, IsFriend = _care.Stage(Buddy.Design.Id) >= BondStage.Close,
        };
        last.Closed += (_, _) => gone.TrySetResult();
        last.Show();
        return gone.Task;
    }

    // ── window ───────────────────────────────────────────────────────────────
    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (_pressedAt is not { } from)
        {
            if (e.LeftButton == MouseButtonState.Released && Buddy.IsPet(e.OriginalSource)) Buddy.Touch(e.GetPosition(Buddy));
            return;
        }
        if (Buddy.IsLifted) return;   // it follows the pointer by itself
        var at = e.GetPosition(this);
        var (window, scale) = (DesktopWindow.Bounds(this), DesktopWindow.ScaleOf(this));
        if (!_dragging)
        {
            if (_byFinger && _onPet)
            {
                var way = _stroking ? TouchGestures.OnPet.Stroke : TouchGestures.Judge(at - from);
                _stroking = way == TouchGestures.OnPet.Stroke;
                if (_stroking) Buddy.Touch(e.GetPosition(Buddy));
                if (way != TouchGestures.OnPet.Lift) return;
            }
            // A click with a slightly unsteady hand is still a click.
            else if (Math.Abs(at.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(at.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _dragging = true;
            // Held by its body, it hangs from the pointer. By the keyboard, everything just moves.
            if (_onPet && Buddy.Lift())
            {
                CarryLiftChanged?.Invoke(true);
                if (Buddy.MayCarryAcross()) _care.CrossingThought("thoughtCarried", 30);
                _beforeLift = window.TopLeft;
                _carryWarning = null;
                Tools.Visibility = Visibility.Collapsed;
                _care.Lift(DateTime.UtcNow, Today);
                return;
            }
            _toMiddle = new Vector(window.Width / 2 - from.X * scale, window.Height / 2 - from.Y * scale);
        }
        DesktopWindow.MoveMiddleTo(this, window.TopLeft + (Vector)at * scale + _toMiddle);
    }

    private void EndDrag()
    {
        if (_pressedAt == null) return;
        _pressedAt = null;
        CarryLiftChanged?.Invoke(false);
        Buddy.PutDown();
        ReleaseMouseCapture();
        if (!_dragging) return;
        var s = SettingsStore.Load();
        s.KeyWidgetSpot = DesktopWindow.Spot(this);
        SettingsStore.Save(s);
    }

    private Point _beforeLift;
    private bool _carryingAway;
    private string? _carryWarning;

    internal void FollowCarryLeft()
    {
        var feet = Buddy.FeetOnScreen;
        var settings = SettingsStore.Load();
        _carryingAway = true;
        CarryLiftChanged?.Invoke(false);
        _pressedAt = null;
        Buddy.PutDown();
        ReleaseMouseCapture();
        DesktopWindow.Settle(this, _beforeLift);
        ShowHome(settings);
        ShowCarryScene(feet, leaving: true, settings);
    }

    internal void FollowCarryReturned()
    {
        _carryingAway = false;
        StopCrossing();
        ShowHome(SettingsStore.Load());
        Dispatcher.BeginInvoke(() => Buddy.TellOnCrossing(Buddy.Lines.Travel("wayClosed").Text));
    }

    internal void FollowCarryRefused(string reason)
    {
        if (_carryWarning == reason) return;
        _carryWarning = reason;
        Buddy.TellOnCrossing(reason == "pets.follow.moveOffline" ? Buddy.Lines.Travel("wayClosed").Text :
            PetFollowText.MoveTip(reason, _care.Following?.MovePeerName));
    }

    private void UsePendingDrop()
    {
        var settings = SettingsStore.Load();
        if (!IsLoaded || !CanReceivePet || !_care.CanCare || settings.KeyWidgetPendingDrop is not { } drop) return;
        var at = new Point(drop.X, drop.Y);
        if (DesktopWindow.Monitors().Any(m => m.Bounds.Contains(at))) FollowCarryLanded(at, null, animate: false);
        else
        {
            settings.KeyWidgetPendingDrop = null;
            SettingsStore.Save(settings);
        }
    }

    internal void FollowCarryLanded(Point at, Dangle? swing, bool animate = true)
    {
        var settings = SettingsStore.Load();
        ShowHome(settings);
        UpdateLayout();
        var bounds = DesktopWindow.Bounds(this);
        var grip = Buddy.FeetOnScreen - new Vector(0, (PetFigure.FeetY - PetFigure.GripY + PetActs.LiftHeight)
            * DesktopWindow.ScaleOf(this) * Math.Clamp(settings.KeyWidgetScale, 0.5, 2));
        DesktopWindow.Settle(this, bounds.TopLeft + (at - grip));
        // A monitor change also changes the distance from the window corner to the grip.
        UpdateLayout();
        var feet = Buddy.FeetOnScreen;
        var target = at + new Vector(0, (PetFigure.FeetY - PetFigure.GripY + PetActs.LiftHeight)
            * DesktopWindow.ScaleOf(this) * Math.Clamp(settings.KeyWidgetScale, 0.5, 2));
        DesktopWindow.Settle(this, DesktopWindow.Position(this) + (target - feet));
        ClampToScreen();
        settings.KeyWidgetSpot = DesktopWindow.Spot(this);
        settings.KeyWidgetPendingDrop = null;
        SettingsStore.Save(settings);
        if (animate)
        {
            Buddy.PutDownFromPeer(at, swing);
            ShowCarryScene(Buddy.FeetOnScreen, leaving: false, settings);
            if (_care.CarriedDizzy) Buddy.DizzyFromCrossing();
        }
    }

    private void ShowCarryScene(Point feet, bool leaving, AppSettings settings)
    {
        if (!_care.AnimateFollow() || !AnimateCrossing(SystemParameters.ClientAreaAnimation, IsVisible, settings.KeyWidgetShowPet, _paused)) return;
        StopCrossing();
        var area = DesktopWindow.WorkArea(this);
        var trip = _crossing = new PetTripWindow(Buddy.Design, Trip.Walk, Math.Clamp(settings.KeyWidgetScale, 0.5, 2),
            DesktopWindow.ScaleOf(this), () => feet, area, Buddy.Lines, clickThrough: true)
        {
            CarryScene = leaving, CrossingSide = _care.Following?.CarryExitSide ?? PetSide.Right, Narrate = settings.KeyWidgetTripNarration,
            CarryDizzy = !leaving && _care.CarriedDizzy,
        };
        trip.Closed += (_, _) => { _crossing = null; ShowHome(SettingsStore.Load()); };
        ShowHome(settings);
        trip.Show();
    }

    private void SetPinned(bool pinned)
    {
        Topmost = pinned;
        ShowPinned();
        var s = SettingsStore.Load();
        s.KeyWidgetPinned = pinned;
        SettingsStore.Save(s);
    }

    private void ShowPinned()
    {
        PinGlyph.Text = Topmost ? "\uE840" : "\uE718";
        PinGlyph.SetResourceReference(TextBlock.ForegroundProperty, Topmost ? "Accent" : "TextSecondary");
    }

    private void Place()
    {
        var s = SettingsStore.Load();
        var (middleX, middleY) = (ActualWidth / 2, ActualHeight / 2);
        DesktopWindow.Restore(this, s.KeyWidgetSpot, s.KeyWidgetLeft, s.KeyWidgetTop, mayStickOut: new Thickness(middleX, middleY, -middleX, -middleY),
            main => new Point(main.Work.Right - (ActualWidth + 24) * main.Scale, main.Work.Bottom - (ActualHeight + 12) * main.Scale));
        ClampToScreen();
    }

    private void ClampToScreen()
    {
        if (!IsLoaded || !IsVisible) return;
        var bounds = DesktopWindow.Bounds(this);
        var work = DesktopWindow.WorkArea(this);
        if (bounds.Width <= 0 || bounds.Height <= 0 || work.Width <= 0 || work.Height <= 0) return;
        var left = bounds.Width >= work.Width
            ? work.Left
            : Math.Clamp(bounds.Left, work.Left, work.Right - bounds.Width);
        var top = bounds.Height >= work.Height
            ? work.Top
            : Math.Clamp(bounds.Top, work.Top, work.Bottom - bounds.Height);
        if (Math.Abs(left - bounds.Left) > 1 || Math.Abs(top - bounds.Top) > 1)
            DesktopWindow.Settle(this, new Point(left, top));
    }

    private static DispatcherTimer OneShot(int ms, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        return timer;
    }

    private void ApplyWindowStyles() => DesktopWindow.KeepInBackground(this, SettingsStore.Load().KeyWidgetClickThrough);
}
