using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Views.Deploy;

/// <summary>The global instruction files of the coding agents side by side. All are Markdown, so one can be
/// copied over another; the replaced file is kept next to it.</summary>
public partial class AgentInstructionsWindow : Window
{
    private static readonly (string Name, string Relative)[] Agents =
    {
        ("Claude Code · CLAUDE.md", @".claude\CLAUDE.md"),
        ("Codex · AGENTS.md", @".codex\AGENTS.md"),
        ("Antigravity · GEMINI.md", @".gemini\GEMINI.md"),
    };

    public AgentInstructionsWindow()
    {
        InitializeComponent();
        foreach (var (name, _) in Agents)
        {
            LeftPick.Items.Add(name);
            RightPick.Items.Add(name);
        }
        LeftPick.SelectedIndex = 0;
        RightPick.SelectedIndex = 1;
    }

    private static string PathOf(ComboBox pick)
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Agents[pick.SelectedIndex].Relative);

    private void OnPick(object sender, SelectionChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        if (LeftPick.SelectedIndex < 0 || RightPick.SelectedIndex < 0) return;
        Show(PathOf(LeftPick), LeftText, LeftInfo, LeftOpen);
        Show(PathOf(RightPick), RightText, RightInfo, RightOpen);
        var different = LeftPick.SelectedIndex != RightPick.SelectedIndex && LeftText.Text != RightText.Text;
        CopyRight.IsEnabled = different && File.Exists(PathOf(LeftPick));
        CopyLeft.IsEnabled = different && File.Exists(PathOf(RightPick));
    }

    private static void Show(string path, TextBox text, TextBlock info, Button open)
    {
        var exists = File.Exists(path);
        try { text.Text = exists ? File.ReadAllText(path) : ""; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { text.Text = e.Message; }
        info.Text = exists ? path : Localizer.Format("backup.instructions.missing", path);
        open.IsEnabled = exists;
    }

    private void Copy(ComboBox from, ComboBox to)
    {
        var (source, target) = (PathOf(from), PathOf(to));
        if (Dialogs.Show(Localizer.Format("backup.instructions.confirm", source, target), Title,
                MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (File.Exists(target)) File.Copy(target, $"{target}.bak.{DateTime.Now:yyyyMMddHHmmss}", true);
            File.Copy(source, target, true);
            AuditLog.Action($"复制指令文件：{source} → {target}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Dialogs.Show(e.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        Refresh();
    }

    private void OnCopyRight(object sender, RoutedEventArgs e) => Copy(LeftPick, RightPick);
    private void OnCopyLeft(object sender, RoutedEventArgs e) => Copy(RightPick, LeftPick);
    private void OnOpenLeft(object sender, RoutedEventArgs e) => Open(PathOf(LeftPick));
    private void OnOpenRight(object sender, RoutedEventArgs e) => Open(PathOf(RightPick));

    private static void Open(string path)
        => Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { path }, UseShellExecute = false });
}
