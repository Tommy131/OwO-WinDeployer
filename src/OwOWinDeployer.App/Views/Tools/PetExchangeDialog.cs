using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.ViewModels.Shell;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>Exchange snacks within one pet's pantry or across two pets, priced by fullness value.</summary>
public sealed class PetExchangeDialog : Window
{
    private readonly PetCare _care;
    private readonly IReadOnlyList<PetDesign> _pets;
    private readonly ComboBox _fromPet = new(), _fromSnack = new(), _toPet = new(), _toSnack = new();
    private readonly TextBlock _countText = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, MinWidth = 32, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
    private readonly TextBlock _waste = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Button _confirm = new() { MinWidth = 88 };
    private int _giveCount = 1;

    public PetExchangeDialog(PetCare care, IReadOnlyList<PetDesign> pets, string? initialPetId)
    {
        (_care, _pets) = (care, pets);
        Title = Localizer.T("pets.exchange.title");
        Width = 480;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = Brush("PageBg");
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);

        StyleCombo(_fromPet, Localizer.T("pets.exchange.from"));
        StyleCombo(_fromSnack, Localizer.T("pets.exchange.fromSnack"));
        StyleCombo(_toPet, Localizer.T("pets.exchange.to"));
        StyleCombo(_toSnack, Localizer.T("pets.exchange.toSnack"));

        foreach (var pet in pets)
        {
            var label = _care.DisplayName(pet);
            _fromPet.Items.Add(new ComboBoxItem { Content = label, Tag = pet });
            _toPet.Items.Add(new ComboBoxItem { Content = label, Tag = pet });
        }

        var startIdx = 0;
        if (!string.IsNullOrEmpty(initialPetId))
            for (var i = 0; i < pets.Count; i++)
                if (pets[i].Id == initialPetId) { startIdx = i; break; }
        _fromPet.SelectedIndex = startIdx;
        _toPet.SelectedIndex = startIdx;

        _fromPet.SelectionChanged += (_, _) => { FillSnacks(_fromPet, _fromSnack, isTarget: false); UpdatePreview(); };
        _toPet.SelectionChanged += (_, _) => { FillSnacks(_toPet, _toSnack, isTarget: true); UpdatePreview(); };
        _fromSnack.SelectionChanged += (_, _) => { _giveCount = 1; UpdatePreview(); };
        _toSnack.SelectionChanged += (_, _) => UpdatePreview();

        FillSnacks(_fromPet, _fromSnack, isTarget: false);
        FillSnacks(_toPet, _toSnack, isTarget: true);
        // The pet on the desktop goes on earning and eating while this is open.
        _care.Changed += Recount;
        _care.BundleReplaced += Close;
        _care.HomeChanged += CheckHome;
        Closed += (_, _) => { _care.Changed -= Recount; _care.BundleReplaced -= Close; _care.HomeChanged -= CheckHome; };
        void CheckHome() => UpdatePreview();

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Label(Localizer.T("pets.exchange.from")));
        root.Children.Add(TwoCols(_fromPet, _fromSnack));

        root.Children.Add(Label(Localizer.T("pets.exchange.count")));
        var countRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        var minus = MiniBtn("−", Localizer.T("pets.exchange.less"));
        minus.MinWidth = 34;
        minus.Click += (_, _) => { if (_giveCount > 1) { _giveCount--; UpdatePreview(); } };
        var plus = MiniBtn("+", Localizer.T("pets.exchange.more"));
        plus.MinWidth = 34;
        plus.Click += (_, _) =>
        {
            if (SelectedPet(_fromPet) is { } fp && SelectedSnack(_fromSnack) is { } fs && _giveCount < _care.Left(fp.Id, fs))
            {
                _giveCount++;
                UpdatePreview();
            }
        };
        _countText.Foreground = Brush("TextPrimary");
        countRow.Children.Add(minus);
        countRow.Children.Add(_countText);
        countRow.Children.Add(plus);
        root.Children.Add(countRow);

        root.Children.Add(Label(Localizer.T("pets.exchange.to")));
        root.Children.Add(TwoCols(_toPet, _toSnack));

        var previewCard = new Border
        {
            CornerRadius = Skin.Radius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = Brush("BorderSoft"),
            Background = Brush("CardBg"),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 14, 0, 0),
        };
        var previewStack = new StackPanel();
        previewStack.Children.Add(_summary);
        previewStack.Children.Add(_waste);
        previewCard.Child = previewStack;
        root.Children.Add(previewCard);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var cancel = MiniBtn(Localizer.T("common.cancel"), Localizer.T("common.cancel"));
        cancel.IsCancel = true;
        cancel.MinWidth = 80;
        cancel.Click += (_, _) => DialogResult = false;

        _confirm.Content = Localizer.T("pets.exchange.confirm");
        _confirm.IsDefault = true;
        _confirm.Margin = new Thickness(8, 0, 0, 0);
        if (Application.Current.TryFindResource("PrimaryButton") is Style primary) _confirm.Style = primary;
        AutomationProperties.SetName(_confirm, Localizer.T("pets.exchange.confirm"));
        _confirm.Click += (_, _) =>
        {
            if (SelectedPet(_fromPet) is not { } fp || SelectedSnack(_fromSnack) is not { } fs
                || SelectedPet(_toPet) is not { } tp || SelectedSnack(_toSnack) is not { } ts) return;
            if (!_care.CanCare)
            {
                if (_care.Following?.AskOwner(new(PetAction.Exchange, fp.Id, tp.Id, From: fs, To: ts, Count: _giveCount)) == true)
                    DialogResult = true;
                return;
            }
            if (_care.Exchange(fp.Id, fs, _giveCount, tp.Id, ts, DateTime.UtcNow).Ok) DialogResult = true;
            else Recount();
        };

        btns.Children.Add(cancel);
        btns.Children.Add(_confirm);
        root.Children.Add(btns);
        Content = root;
        UpdatePreview();
    }

    private void FillSnacks(ComboBox petBox, ComboBox snackBox, bool isTarget)
    {
        var pet = SelectedPet(petBox);
        var prev = SelectedSnack(snackBox);
        snackBox.Items.Clear();
        if (pet == null) return;
        foreach (var snack in pet.Menu)
        {
            var item = new ComboBoxItem { Content = Shelf(pet, snack), Tag = snack };
            snackBox.Items.Add(item);
        }
        var pick = prev is { } p && pet.Menu.Contains(p) ? pet.Menu.ToList().IndexOf(p) : isTarget && pet.Menu.Count > 1 ? 1 : 0;
        snackBox.SelectedIndex = Math.Clamp(pick, 0, Math.Max(0, snackBox.Items.Count - 1));
    }

    private string Shelf(PetDesign pet, Snack snack)
        => $"{SnackNames.Of(snack)} (+{Snacks.Nutrition(snack).Fullness}% · {_care.Left(pet.Id, snack)}/{PetCare.MostSnacks})";

    /// <summary>The counts changed: the same choices with the new numbers.</summary>
    private void Recount()
    {
        foreach (var (petBox, snackBox) in new[] { (_fromPet, _fromSnack), (_toPet, _toSnack) })
            if (SelectedPet(petBox) is { } pet)
                foreach (ComboBoxItem item in snackBox.Items)
                    if (item.Tag is Snack snack) item.Content = Shelf(pet, snack);
        if (SelectedPet(_fromPet) is { } from && SelectedSnack(_fromSnack) is { } given)
            _giveCount = Math.Clamp(_giveCount, 1, Math.Max(1, _care.Left(from.Id, given)));
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        _countText.Text = _giveCount.ToString();
        if (SelectedPet(_fromPet) is not { } fp || SelectedSnack(_fromSnack) is not { } fs
            || SelectedPet(_toPet) is not { } tp || SelectedSnack(_toSnack) is not { } ts)
        {
            _confirm.IsEnabled = false;
            return;
        }

        var res = _care.PreviewExchange(fp.Id, fs, _giveCount, tp.Id, ts);
        var fromName = SnackNames.Of(fs);
        var toName = SnackNames.Of(ts);
        var giveTotal = _giveCount * Snacks.Nutrition(fs).Fullness;
        var unitTarget = Snacks.Nutrition(ts).Fullness;

        if (res.Ok)
        {
            _summary.Foreground = Brush("TextPrimary");
            _summary.Text = Localizer.Format("pets.exchange.preview", _giveCount, fromName, giveTotal, res.Received, toName, res.Received * unitTarget);
            if (res.WastedValue > 0)
            {
                _waste.Foreground = Brush("WarnFg");
                _waste.Text = Localizer.Format("pets.exchange.waste", res.WastedValue);
                _waste.Visibility = Visibility.Visible;
            }
            else
            {
                _waste.Visibility = Visibility.Collapsed;
            }
            _confirm.IsEnabled = _care.CanCare || _care.Following?.CanAskOwner == true;
        }
        else
        {
            _summary.Foreground = Brush("FailFg");
            _summary.Text = Localizer.T("pets.exchange.err." + (res.Reason ?? "same"));
            if (res.Reason == "insufficient")
            {
                _waste.Foreground = Brush("TextSecondary");
                _waste.Text = Localizer.Format("pets.exchange.needMore", giveTotal, unitTarget);
                _waste.Visibility = Visibility.Visible;
            }
            else
            {
                _waste.Visibility = Visibility.Collapsed;
            }
            _confirm.IsEnabled = false;
        }
    }

    private static PetDesign? SelectedPet(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as PetDesign;
    private static Snack? SelectedSnack(ComboBox box) => (box.SelectedItem as ComboBoxItem)?.Tag as Snack?;

    private static Grid TwoCols(UIElement left, UIElement right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    private static TextBlock Label(string text)
        => new() { Text = text, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brush("TextSecondary"), Margin = new Thickness(0, 10, 0, 5) };

    private static void StyleCombo(ComboBox box, string a11yName)
    {
        box.Height = 32;
        if (Application.Current.TryFindResource(typeof(ComboBox)) is Style st) box.Style = st;
        AutomationProperties.SetName(box, a11yName);
    }

    private static Button MiniBtn(string caption, string a11yName)
    {
        var b = new Button { Content = caption, MinHeight = 32 };
        if (Application.Current.TryFindResource("MiniButton") is Style st) b.Style = st;
        AutomationProperties.SetName(b, a11yName);
        return b;
    }

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
}

/// <summary>The two names: that of the pet, and what the pets call the user. An empty box goes back to the default.</summary>
public sealed class PetRenameDialog : Window
{
    public string? ResultName { get; private set; }
    public string? UserName { get; private set; }

    public PetRenameDialog(string currentName, string defaultName, string userName)
    {
        Title = Localizer.T("pets.rename");
        Width = 400;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        Background = Brush("PageBg");
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);

        var root = new StackPanel { Margin = new Thickness(20) };
        TextBox Ask(string label, string hint, string value, double above)
        {
            root.Children.Add(new TextBlock { Text = label, FontSize = 13.5, Foreground = Brush("TextPrimary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) });
            var input = new TextBox { Text = value, MaxLength = PetWords.MostLetters, FontSize = 14, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 6, 0, 4) };
            if (Application.Current.TryFindResource(typeof(TextBox)) is Style style) input.Style = style;
            AutomationProperties.SetName(input, label);
            root.Children.Add(input);
            root.Children.Add(new TextBlock { Text = hint, FontSize = 12, Foreground = Brush("TextTertiary"), TextWrapping = TextWrapping.Wrap });
            return input;
        }
        var box = Ask(Localizer.Format("pets.rename.prompt", defaultName), Localizer.T("pets.rename.hint"), currentName, 0);
        var user = Ask(Localizer.T("pets.rename.user"), Localizer.T("pets.rename.userHint"), userName, 18);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = Localizer.T("common.cancel"), MinWidth = 80, IsCancel = true };
        if (Application.Current.TryFindResource("MiniButton") is Style mini) cancel.Style = mini;
        AutomationProperties.SetName(cancel, Localizer.T("common.cancel"));
        cancel.Click += (_, _) => DialogResult = false;

        var ok = new Button { Content = Localizer.T("common.save"), MinWidth = 84, Margin = new Thickness(8, 0, 0, 0), IsDefault = true };
        if (Application.Current.TryFindResource("PrimaryButton") is Style pri) ok.Style = pri;
        AutomationProperties.SetName(ok, Localizer.T("common.save"));
        ok.Click += (_, _) => { (ResultName, UserName) = (box.Text.Trim(), user.Text.Trim()); DialogResult = true; };

        btns.Children.Add(cancel);
        btns.Children.Add(ok);
        root.Children.Add(btns);
        Content = root;
        Loaded += (_, _) => { box.SelectAll(); box.Focus(); };
    }

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
}
