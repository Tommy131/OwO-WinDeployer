using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DragFilesPrototype;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is not [_] and not ["--self-test", _])
        {
            Console.Error.WriteLine("Usage: DragFilesPrototype [--self-test] <scratch directory>");
            return 2;
        }

        var target = Path.GetFullPath(args[^1]);
        var round = Directory.CreateDirectory(Path.Combine(target, Guid.NewGuid().ToString("N"))).FullName;
        var original = Directory.CreateDirectory(Path.Combine(round, "source")).FullName;
        var staging = Directory.CreateDirectory(Path.Combine(round, "receiver")).FullName;
        var file = Path.Combine(original, "drag-sample.txt");
        File.WriteAllText(file, "Cross-machine drag prototype");
        if (args.Length == 2)
        {
            var data = FileDrop(Stage(file, staging));
            var paths = data.GetFileDropList();
            if (paths.Count != 1 || paths[0] != Path.Combine(staging, Path.GetFileName(file))
                || File.ReadAllText(paths[0]!) != File.ReadAllText(file)) return 1;
            Console.WriteLine("Staging and FileDrop payload passed.");
            return 0;
        }

        var source = new Button { Content = "1. Drag the sample from here" };
        var boundary = new Button { Content = "2. Cross into this area", AllowDrop = true };
        var receiver = new Button { Content = "3. Drag the staged copy to a folder", IsEnabled = false };
        var status = new TextBlock { Text = "Ready", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8) };
        var panel = new StackPanel();
        foreach (var button in new[] { source, boundary, receiver })
        {
            button.Padding = new Thickness(8);
            button.Margin = new Thickness(8);
            panel.Children.Add(button);
        }
        panel.Children.Add(status);

        var crossing = false;
        var dragging = false;
        string? staged = null;
        boundary.DragEnter += (_, e) =>
        {
            if (!dragging || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            crossing = true;
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        };
        source.QueryContinueDrag += (_, e) =>
        {
            if (!crossing && !e.EscapePressed) return;
            if (e.EscapePressed) crossing = false;
            e.Action = DragAction.Cancel;
            e.Handled = true;
        };
        RideDrag(source, () =>
        {
            dragging = true;
            crossing = false;
            staged = null;
            receiver.IsEnabled = false;
            DragDrop.DoDragDrop(source, FileDrop(file), DragDropEffects.Copy);
            dragging = false;
            if (!crossing) { status.Text = "Source drag ended without a handoff."; return; }
            // A real receiver would obtain the file by transfer and own a separate STA drag loop.
            staged = Stage(file, staging);
            receiver.IsEnabled = true;
            status.Text = "Source drag cancelled at the boundary. Staged a copy for a fresh drag.";
        });
        RideDrag(receiver, () =>
        {
            if (staged == null) return;
            var effect = DragDrop.DoDragDrop(receiver, FileDrop(staged), DragDropEffects.Copy);
            status.Text = effect == DragDropEffects.Copy ? "Target accepted the copy." : "Cancelled or target declined.";
        });
        return new Application().Run(new Window { Title = "File drag prototype", Width = 400, Height = 290, Content = panel });
    }

    private static string Stage(string source, string directory)
    {
        var path = Path.Combine(directory, Path.GetFileName(source));
        if (File.Exists(path))
            directory = Directory.CreateDirectory(Path.Combine(directory, Guid.NewGuid().ToString("N"))).FullName;
        path = Path.Combine(directory, Path.GetFileName(source));
        File.Copy(source, path);
        return path;
    }

    private static DataObject FileDrop(string path)
    {
        var paths = new StringCollection { path };
        var data = new DataObject();
        data.SetFileDropList(paths);
        return data;
    }

    private static void RideDrag(Button source, Action start)
    {
        Point? press = null;
        source.PreviewMouseLeftButtonDown += (_, e) => press = e.GetPosition(source);
        source.PreviewMouseLeftButtonUp += (_, _) => press = null;
        source.MouseMove += (_, e) =>
        {
            if (press is not { } origin || e.LeftButton != MouseButtonState.Pressed) return;
            var offset = e.GetPosition(source) - origin;
            if (Math.Abs(offset.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(offset.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            press = null;
            start();
        };
    }
}
