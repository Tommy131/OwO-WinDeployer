using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace OwOWinDeployer.App.Services.Infra;

public enum ThemeMode { System, Light, Dark }

/// <summary>
/// Live switching of the theme (light / dark) and of the look (<see cref="UiStyle"/>). ThemeManager replaces the
/// app's brush resources wholesale on every change, and the skin dictionary when the look changes; because every
/// usage is a DynamicResource, controls re-resolve instantly. It also flips the native (DWM)
/// title-bar between light/dark so the OS window chrome matches.
/// </summary>
public static class ThemeManager
{
    private static bool _dark;

    /// <summary>True when the currently-applied theme resolves to dark (explicit dark, or system + OS dark).
    /// Read by windows that pick native effects (e.g. the desktop widget's glass tint) rather than brushes.</summary>
    public static bool IsDark => _dark;

    /// <summary>The look in use.</summary>
    public static UiStyle Style { get; private set; }

    /// <summary>Raised after the palette is swapped, so windows that pick colours in code (not via DynamicResource)
    /// — e.g. the desktop widget's glass tint — can refresh live instead of waiting for the next redraw.</summary>
    public static event Action? ThemeChanged;

    /// <summary>Raised just before another look is applied, while the old one is still on the screen.</summary>
    public static event Action? StyleChanging;

    public static void Apply(ThemeMode mode, UiStyle style)
    {
        var res = Application.Current?.Resources;
        if (res == null) return;

        if (style != Style) StyleChanging?.Invoke();
        _dark = mode == ThemeMode.Dark || (mode == ThemeMode.System && IsSystemDark());
        var skins = res.MergedDictionaries;
        if (skins.Count == 0 || skins[0].Source is not { } current || current != Skin.Source(style))
        {
            var skin = new ResourceDictionary { Source = Skin.Source(style) };
            if (skins.Count == 0) skins.Add(skin); else skins[0] = skin;
        }
        Style = style;
        // Replace each brush wholesale (new, unfrozen); DynamicResource usages re-resolve.
        var old = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
        foreach (var (key, brush) in Skin.Brushes(style, _dark))
        {
            if (res[key] is Brush before) old[before] = key;
            res[key] = brush;
        }
        foreach (Window w in Application.Current!.Windows) Rebind(w, old);

        // Recolor every open window's native title bar to match.
        if (Application.Current?.Windows is { } windows)
            foreach (Window w in windows) ApplyTitleBar(w);

        ThemeChanged?.Invoke();
    }

    /// <summary>Flip a single window's native title bar to the current theme. Safe to call any time;
    /// re-applied on SourceInitialized so windows opened after Apply() still match.</summary>
    // A window built in code holds the brushes it found when it was made. Where one of those is still set, the element is
    // told to look the colour up from now on.
    internal static void Rebind(DependencyObject element, IReadOnlyDictionary<object, string> old)
    {
        if (element is FrameworkElement or FrameworkContentElement)
        {
            var found = new List<(DependencyProperty Property, string Key)>();
            for (var values = element.GetLocalValueEnumerator(); values.MoveNext();)
                if (values.Current.Value is Brush brush && old.TryGetValue(brush, out var key)) found.Add((values.Current.Property, key));
            foreach (var (property, key) in found)
                if (element is FrameworkElement e) e.SetResourceReference(property, key);
                else ((FrameworkContentElement)element).SetResourceReference(property, key);
        }
        foreach (var child in LogicalTreeHelper.GetChildren(element))
            if (child is DependencyObject next) Rebind(next, old);
    }

    public static void ApplyTitleBar(Window? w)
    {
        if (w == null) return;
        try
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;
            int on = _dark ? 1 : 0;
            // DWMWA_USE_IMMERSIVE_DARK_MODE = 20 (Win10 20H1+/Win11). 19 was the pre-release id.
            if (DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));
            // DWMWA_CAPTION_COLOR = 35 (Win11; Win10 refuses it, which is fine). Clear paints the title bar of a dialog
            // in the colour of its page, so that the two are one surface. -1 is the system default.
            var caption = -1;
            if (Style == UiStyle.Clear && Application.Current?.TryFindResource("PageBg") is SolidColorBrush { Color: var c }) caption = c.R | c.G << 8 | c.B << 16;
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
        }
        catch { /* DWM unavailable — leave default chrome */ }
    }

    public static ThemeMode Parse(string? s) => s switch
    {
        "dark" => ThemeMode.Dark,
        "light" => ThemeMode.Light,
        _ => ThemeMode.System,
    };

    private static bool IsSystemDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (k?.GetValue("AppsUseLightTheme") is int v) return v == 0;
        }
        catch { /* default light */ }
        return false;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}
