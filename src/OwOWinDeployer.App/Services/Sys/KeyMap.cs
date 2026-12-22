using System.Runtime.InteropServices;
using System.Windows;

namespace OwOWinDeployer.App.Services.Sys;

/// <summary>One key of the drawn keyboard. <paramref name="Id"/> is its scan code (+0x100 for E0, +0x200 for E1
/// keys), which names a position, not a letter. Bounds are in key units; <paramref name="Extra"/> is the second
/// part of the L-shaped ISO Enter key. A null legend means "ask the current keyboard layout".</summary>
public sealed record KeyCap(int Id, Rect Bounds, string? Legend, bool IsModifier, Rect? Extra = null);

/// <summary>The key positions of a full-size keyboard, in its ANSI (US) or ISO (European) form.</summary>
public static class KeyMap
{
    public const double Width = 22.5, Height = 6.25;
    /// <summary>Left edges of the arrow/navigation block and of the number pad.</summary>
    public const double NavigationX = 15.25, NumpadX = 18.5;

    /// <summary>The key next to the left Shift that only ISO keyboards have.</summary>
    public const int IsoOnlyKey = 0x56;

    public static IReadOnlyList<KeyCap> Build(bool iso)
    {
        var keys = new List<KeyCap>(105);
        void Key(int id, double x, double y, string? legend = null, double w = 1, double h = 1, bool modifier = false)
            => keys.Add(new KeyCap(id, new Rect(x, y, w, h), legend, modifier));
        void Row(double x, double y, int firstId, int count) { for (var i = 0; i < count; i++) Key(firstId + i, x + i, y); }

        Key(0x01, 0, 0, "Esc", modifier: true);
        for (var i = 0; i < 12; i++) Key(i < 10 ? 0x3B + i : 0x57 + i - 10, 2 + i + i / 4 * 0.5, 0, $"F{i + 1}", modifier: i is >= 4 and < 8);
        Key(0x137, 15.25, 0, "Prt", modifier: true); Key(0x46, 16.25, 0, "Scr", modifier: true); Key(0x21D, 17.25, 0, "Pse", modifier: true);

        const double r1 = 1.25, r2 = 2.25, r3 = 3.25, r4 = 4.25, r5 = 5.25;
        Key(0x29, 0, r1); Row(1, r1, 0x02, 12); Key(0x0E, 13, r1, "⌫", 2, modifier: true);
        Key(0x0F, 0, r2, "Tab", 1.5, modifier: true); Row(1.5, r2, 0x10, 12);
        Key(0x3A, 0, r3, "Caps", 1.75, modifier: true); Row(1.75, r3, 0x1E, 11);
        if (iso)
        {
            Key(0x2B, 12.75, r3);
            keys.Add(new KeyCap(0x1C, new Rect(13.75, r2, 1.25, 2), "⏎", true, new Rect(13.5, r2, 1.5, 1)));
            Key(0x2A, 0, r4, "Shift", 1.25, modifier: true); Key(IsoOnlyKey, 1.25, r4);
        }
        else
        {
            Key(0x2B, 13.5, r2, w: 1.5);
            Key(0x1C, 12.75, r3, "Enter", 2.25, modifier: true);
            Key(0x2A, 0, r4, "Shift", 2.25, modifier: true);
        }
        Row(2.25, r4, 0x2C, 10); Key(0x36, 12.25, r4, "Shift", 2.75, modifier: true);

        Key(0x1D, 0, r5, "Ctrl", 1.25, modifier: true); Key(0x15B, 1.25, r5, "Win", 1.25, modifier: true); Key(0x38, 2.5, r5, "Alt", 1.25, modifier: true);
        Key(0x39, 3.75, r5, "", 6.25);
        Key(0x138, 10, r5, iso ? "AltGr" : "Alt", 1.25, modifier: true); Key(0x15C, 11.25, r5, "Win", 1.25, modifier: true);
        Key(0x15D, 12.5, r5, "☰", 1.25, modifier: true); Key(0x11D, 13.75, r5, "Ctrl", 1.25, modifier: true);

        Key(0x152, 15.25, r1, "Ins", modifier: true); Key(0x147, 16.25, r1, "Hm", modifier: true); Key(0x149, 17.25, r1, "PU", modifier: true);
        Key(0x153, 15.25, r2, "Del", modifier: true); Key(0x14F, 16.25, r2, "End", modifier: true); Key(0x151, 17.25, r2, "PD", modifier: true);
        Key(0x148, 16.25, r4, "↑", modifier: true); Key(0x14B, 15.25, r5, "←", modifier: true); Key(0x150, 16.25, r5, "↓", modifier: true); Key(0x14D, 17.25, r5, "→", modifier: true);

        Key(0x45, 18.5, r1, "Num", modifier: true); Key(0x135, 19.5, r1, "/", modifier: true); Key(0x37, 20.5, r1, "*", modifier: true); Key(0x4A, 21.5, r1, "-", modifier: true);
        for (var i = 0; i < 3; i++) { Key(0x47 + i, 18.5 + i, r2, $"{7 + i}"); Key(0x4B + i, 18.5 + i, r3, $"{4 + i}"); Key(0x4F + i, 18.5 + i, r4, $"{1 + i}"); }
        Key(0x4E, 21.5, r2, "+", h: 2, modifier: true); Key(0x11C, 21.5, r4, "⏎", h: 2, modifier: true);
        Key(0x52, 18.5, r5, "0", 2); Key(0x53, 20.5, r5, ".");
        return keys;
    }

    /// <summary>What the key types with a given Windows keyboard layout, e.g. "Z" where a US keyboard has "Y".</summary>
    public static string Legend(int id, IntPtr layout)
    {
        var vk = MapVirtualKeyEx((uint)id & 0xFF, 1, layout);
        return vk == 0 ? "" : Character(vk, layout);
    }

    public static string Character(uint vk, IntPtr layout)
    {
        var c = MapVirtualKeyEx(vk, 2, layout) & 0x7FFF;   // without the dead-key bit
        return c > 32 ? c == 'ß' ? "ß" : char.ToUpperInvariant((char)c).ToString() : "";
    }

    /// <summary>A guess from the layout's language; there is no way to ask the keyboard. It is corrected as soon as
    /// the key that only one of the two forms has is pressed.</summary>
    public static bool IsUsuallyIso(IntPtr layout)
    {
        var language = (int)(layout.ToInt64() & 0xFFFF);
        return language != 0x0409 && (language & 0x3FF) is not (0x04 or 0x11 or 0x12 or 0x1E or 0x2A);   // en-US; zh, ja, ko, th, vi
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyExW")]
    private static extern uint MapVirtualKeyEx(uint code, uint mapType, IntPtr layout);
}
