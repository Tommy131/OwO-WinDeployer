using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Microsoft.Win32;
using OwOWinDeployer.App.ViewModels.Link.Files;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Link.Files;

public partial class FileTransfersView : UserControl
{
    public FileTransfersView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => UpdateTimer();
        Loaded += (_, _) =>
        {
            UpdateTimer();
            // Files can be pasted wherever the focus is on the page, so nobody has to find the right place first.
            if (_window != null) return;
            _window = Window.GetWindow(this);
            if (_window != null) _window.PreviewKeyDown += Paste;
        };
        Unloaded += (_, _) =>
        {
            Model?.Hide();
            if (_window != null) _window.PreviewKeyDown -= Paste;
            _window = null;
        };
    }

    private Window? _window;

    private void TakeFocus(object sender, MouseButtonEventArgs e) => ((UIElement)sender).Focus();

    private FileTransfersViewModel? Model => DataContext as FileTransfersViewModel;

    private void UpdateTimer()
    {
        if (IsLoaded && IsVisible) Model?.Show();
        else Model?.Hide();
    }

    private async void ChooseFiles(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new OpenFileDialog { Multiselect = true, Title = Localizer.T("deviceFiles.chooseFiles") };
            if (dialog.ShowDialog() == true && Model is { } model) await model.SendAsync(dialog.FileNames);
        }
        catch (Exception) { Model?.ShowError(); }
    }

    private async void ChooseFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new OpenFolderDialog { Title = Localizer.T("deviceFiles.chooseFolder") };
            if (dialog.ShowDialog() == true && Model is { } model) await model.SendAsync([dialog.FolderName]);
        }
        catch (Exception) { Model?.ShowError(); }
    }

    private void DragFiles(object sender, DragEventArgs e)
    {
        e.Effects = Model?.CanSend == true && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? e.AllowedEffects & DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void DropFiles(object sender, DragEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (Model is { CanSend: true } model && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
                await model.SendAsync(paths);
        }
        catch (ExternalException) { }
        catch (Exception) { Model?.ShowError(); }
    }

    private async void Paste(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control || Model is not { CanSend: true } model
            || !IsVisible || Keyboard.FocusedElement is TextBoxBase or PasswordBox) return;
        try
        {
            if (!Clipboard.ContainsFileDropList()) return;
            e.Handled = true;
            await model.SendAsync(Clipboard.GetFileDropList().Cast<string>().ToArray());
        }
        catch (ExternalException) { }
        catch (Exception) { Model?.ShowError(); }
    }
}
