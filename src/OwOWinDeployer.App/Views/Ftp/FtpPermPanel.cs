using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Ftp;

/// <summary>A reusable block of per-command permission checkboxes (List / Download / Upload / …) with
/// quick 只读 / 完全 / 无 presets, shared by the user and group dialogs.</summary>
internal sealed class FtpPermPanel
{
    private readonly (FtpPerm Flag, string Text)[] _defs =
    {
        (FtpPerm.List,      Localizer.T("ftp.perm.list")),
        (FtpPerm.Download,  Localizer.T("ftp.perm.download")),
        (FtpPerm.Upload,    Localizer.T("ftp.perm.upload")),
        (FtpPerm.Append,    Localizer.T("ftp.perm.append")),
        (FtpPerm.Delete,    Localizer.T("ftp.perm.delete")),
        (FtpPerm.Rename,    Localizer.T("ftp.perm.rename")),
        (FtpPerm.CreateDir, Localizer.T("ftp.perm.createDir")),
        (FtpPerm.DeleteDir, Localizer.T("ftp.perm.deleteDir")),
    };
    private readonly List<(FtpPerm Flag, CheckBox Box)> _boxes = new();
    private readonly List<Button> _presets = new();

    private RadioButton? _readOnly;
    private RadioButton? _full;
    private RadioButton? _custom;

    public FrameworkElement Build(bool segmented = false)
    {
        var outer = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        outer.Children.Add(new TextBlock { Text = Localizer.T("ftp.perm.title"), FontSize = 12, Foreground = Brush("TextTertiary"), Margin = new Thickness(0, 4, 0, 4) });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (var i = 0; i < _defs.Length; i++)
        {
            var (flag, text) = _defs[i];
            var cb = new CheckBox { Content = text, Margin = new Thickness(0, 3, 12, 3) };
            Grid.SetColumn(cb, i % 2);
            Grid.SetRow(cb, i / 2);
            if (grid.RowDefinitions.Count <= i / 2) grid.RowDefinitions.Add(new RowDefinition());
            grid.Children.Add(cb);
            _boxes.Add((flag, cb));
        }
        if (segmented)
        {
            var track = new Border { HorizontalAlignment = HorizontalAlignment.Left };
            track.SetResourceReference(FrameworkElement.StyleProperty, "SegmentTrack");
            var choices = new WrapPanel();
            _readOnly = Choice("ftp.perm.presetReadOnly");
            _full = Choice("ftp.perm.presetFull");
            _custom = Choice("ftp.perm.custom");
            foreach (var choice in new[] { _readOnly, _full, _custom }) choices.Children.Add(choice);
            track.Child = choices;
            outer.Children.Add(track);
            outer.Children.Add(grid);
            return outer;

            RadioButton Choice(string key)
            {
                var radio = new RadioButton();
                radio.SetResourceReference(FrameworkElement.StyleProperty, "SegmentRadio");
                radio.SetResourceReference(ContentControl.ContentProperty, $"S.{key}");
                radio.Checked += (_, _) => grid.Visibility = _custom?.IsChecked == true
                    ? Visibility.Visible : Visibility.Collapsed;
                return radio;
            }
        }
        outer.Children.Add(grid);

        var presets = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        presets.Children.Add(Preset(Localizer.T("ftp.perm.presetReadOnly"), FtpPerm.ReadOnly));
        presets.Children.Add(Preset(Localizer.T("ftp.perm.presetFull"), FtpPerm.Full));
        presets.Children.Add(Preset(Localizer.T("ftp.perm.presetNone"), FtpPerm.None));
        outer.Children.Add(presets);
        return outer;
    }

    private Button Preset(string text, FtpPerm value)
    {
        var b = new Button { Content = text, MinWidth = 64, Margin = new Thickness(0, 0, 8, 0) };
        if (Application.Current.TryFindResource("MiniButton") is Style s) b.Style = s;
        b.Click += (_, _) => Set(value);
        _presets.Add(b);
        return b;
    }

    public void Set(FtpPerm p)
    {
        foreach (var (flag, box) in _boxes) box.IsChecked = p.HasFlag(flag);
        if (_custom != null)
            (p == FtpPerm.ReadOnly ? _readOnly! : p == FtpPerm.Full ? _full! : _custom).IsChecked = true;
    }

    public FtpPerm Get()
    {
        if (_readOnly?.IsChecked == true) return FtpPerm.ReadOnly;
        if (_full?.IsChecked == true) return FtpPerm.Full;
        var p = FtpPerm.None;
        foreach (var (flag, box) in _boxes) if (box.IsChecked == true) p |= flag;
        return p;
    }

    public void SetEnabled(bool enabled)
    {
        foreach (var (_, box) in _boxes) box.IsEnabled = enabled;
        foreach (var b in _presets) b.IsEnabled = enabled;
        if (_custom != null) _custom.IsEnabled = _readOnly!.IsEnabled = _full!.IsEnabled = enabled;
    }

    private static Brush Brush(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
}
