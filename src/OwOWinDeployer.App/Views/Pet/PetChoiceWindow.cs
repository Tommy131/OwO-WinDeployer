using System.Windows;
using System.Windows.Automation;
using System.Windows.Data;
using System.Windows.Controls;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Pet;

internal sealed class PetChoiceWindow : Window
{
    internal sealed record Option(PetChoiceSave Save, string Id, string Source, bool Together = false)
    {
        internal PetChoiceEntry Entry => Save.Entries[Id];
        public string Description => Together ? Localizer.T("pets.follow.together")
            : Source.Length == 0 ? Details : $"{Source} · {Details}";
        private string Details => Localizer.Format("pets.follow.petDetails", Entry.Name, Entry.Level, Entry.DiaryDays);
    }

    private sealed record Row(CheckBox Pick, ComboBox? Variants, Option[] Options)
    {
        internal Option Selected => Options[Variants?.SelectedIndex ?? 0];
    }
    private sealed record First(string Id, string Name);

    private readonly List<Row> _rows = [];
    private readonly ComboBox _first = new() { MinWidth = 160, DisplayMemberPath = nameof(First.Name) };
    private readonly Button _confirm = new() { IsDefault = true, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
    private readonly bool _restore;
    internal string? Selected => (_first.SelectedItem as First)?.Id;
    internal Option[] Picked => _rows.Where(r => r.Pick.IsChecked == true).Select(r => r.Selected).ToArray();

    internal PetChoiceWindow(IEnumerable<Option> options, string? first, bool restore = false, bool together = false)
    {
        _restore = restore;
        Title = Localizer.T(restore ? "pets.follow.bringBack" : "pets.follow.choosePets");
        Width = 580;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "PageBg");
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        var root = new StackPanel { Margin = new Thickness(20) };
        var groups = options.GroupBy(p => p.Id, StringComparer.Ordinal).ToArray();
        if (!restore && groups.Any(g => g.Count() > 1))
            root.Children.Add(new TextBlock { Text = Localizer.T(together ? "pets.follow.keepDiaries" : "pets.follow.samePet"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        var list = new StackPanel();
        foreach (var group in groups)
        {
            var variants = group.OrderByDescending(option => option.Entry.Progress).ToArray();
            if (together && variants.Length > 1)
                variants = variants.Prepend((variants.FirstOrDefault(p => p.Entry.HasDesign) ?? variants[0]) with { Together = true }).ToArray();
            // The list under the box already tells which save it is.
            string Text(Option option) => variants.Length > 1 ? option.Entry.Name : option.Description;
            var pick = new CheckBox { Content = Label(Text(variants[0])), IsChecked = true, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(pick, Text(variants[0]));
            var row = new StackPanel { Margin = new Thickness(0, 0, 12, 12) };
            row.Children.Add(pick);
            ComboBox? choices = null;
            if (variants.Length > 1)
            {
                choices = new ComboBox { ItemsSource = variants, DisplayMemberPath = nameof(Option.Description), SelectedIndex = 0,
                    Margin = new Thickness(24, 4, 0, 0) };
                choices.SetBinding(ToolTipProperty, new Binding("SelectedItem.Description"));
                AutomationProperties.SetName(choices, Localizer.Format("pets.follow.pickVersion", variants[0].Entry.Name));
                row.Children.Add(choices);
                choices.SelectionChanged += (_, _) =>
                {
                    if (choices.SelectedItem is not Option picked) return;
                    pick.Content = Label(Text(picked));
                    AutomationProperties.SetName(pick, Text(picked));
                    UpdateChoices(Selected);
                };
            }
            pick.Checked += (_, _) => UpdateChoices(Selected);
            pick.Unchecked += (_, _) => UpdateChoices(Selected);
            _rows.Add(new(pick, choices, variants));
            list.Children.Add(row);
        }
        root.Children.Add(new ScrollViewer { Content = list, MaxHeight = 340, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        if (!restore)
        {
            var firstLabel = Localizer.T("pets.follow.showFirst");
            AutomationProperties.SetName(_first, firstLabel);
            root.Children.Add(new TextBlock { Text = firstLabel, Margin = new Thickness(0, 8, 0, 4), TextWrapping = TextWrapping.Wrap });
            root.Children.Add(_first);
        }
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = Localizer.T("common.cancel"), IsCancel = true, MinWidth = 90 };
        cancel.SetResourceReference(StyleProperty, "MiniButton");
        _confirm.Content = Localizer.T(restore ? "pets.follow.bringBack" : "common.ok");
        _confirm.SetResourceReference(StyleProperty, "PrimaryButton");
        _confirm.Click += (_, _) => DialogResult = true;
        buttons.Children.Add(_confirm);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => _rows.FirstOrDefault()?.Pick.Focus();
        UpdateChoices(first);
    }

    private static UIElement Label(string text)
    {
        var row = new DockPanel();
        var icon = new TextBlock { Text = "\uE899", FontFamily = Skin.IconFont, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        return row;
    }

    private void UpdateChoices(string? first)
    {
        var picked = Picked;
        if (_restore) { _confirm.IsEnabled = picked.Length > 0; return; }
        var available = picked.Where(p => p.Entry.HasDesign).ToArray();
        var options = available.Select(p => new First(p.Id, p.Together ? p.Entry.Name : $"{p.Entry.Name} · {p.Source}")).ToArray();
        _first.ItemsSource = options;
        var preferred = available.OrderByDescending(p => p.Entry.Progress).FirstOrDefault()?.Id;
        _first.SelectedItem = options.FirstOrDefault(p => p.Id == first) ?? options.FirstOrDefault(p => p.Id == preferred);
        _confirm.IsEnabled = _first.SelectedItem != null;
    }
}
