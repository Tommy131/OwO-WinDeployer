using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Shell;

/// <summary>Asks for a star on GitHub, and can check by user name whether there is one already.
/// See <see cref="StarReminder"/> for when it comes up by itself.</summary>
public partial class StarDialog : Window
{
    private readonly CancellationTokenSource _closed = new();

    public StarDialog()
    {
        InitializeComponent();
        UserBox.Text = SettingsStore.Load().StarUser ?? "";
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        ContentRendered += (_, _) => GoButton.Focus();
        Closed += (_, _) => _closed.Cancel();
    }

    private void Go_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(AppInfo.RepoUrl) { UseShellExecute = true }); }
        catch (Exception) { Say(AppInfo.RepoUrl); }   // no browser: show the address instead
    }

    private void UserBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Check_Click(sender, e);
    }

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        if (!CheckButton.IsEnabled) return;
        if (StarCheck.UserIn(UserBox.Text) is not { } user) { Say(Localizer.T("star.badname")); return; }

        CheckButton.IsEnabled = false;
        Say(Localizer.T("star.checking"));
        var answer = await StarCheck.AskAsync(user, _closed.Token);
        if (_closed.IsCancellationRequested) return;
        CheckButton.IsEnabled = true;

        if (answer is StarAnswer.Starred or StarAnswer.NotStarred or StarAnswer.NothingVisible)
        {
            var settings = SettingsStore.Load();
            settings.StarUser = user;
            settings.StarSettled |= answer == StarAnswer.Starred;
            SettingsStore.Save(settings);
        }
        if (answer == StarAnswer.Starred)
        {
            GoButton.Visibility = Visibility.Collapsed;
            LaterButton.SetResourceReference(ContentProperty, "S.star.close");
        }
        Say(answer switch
        {
            StarAnswer.Starred => Localizer.T("star.starred"),
            StarAnswer.NotStarred => Localizer.Format("star.not", user),
            StarAnswer.NothingVisible => Localizer.Format("star.hidden", user),
            StarAnswer.NoSuchUser => Localizer.Format("star.nouser", user),
            StarAnswer.TooMany => Localizer.T("star.toomany"),
            _ => Localizer.T("star.unreachable"),
        });
    }

    private void Say(string text)
    {
        Result.Text = text;
        Result.Visibility = Visibility.Visible;
        UIElementAutomationPeer.CreatePeerForElement(Result)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
