using System.Runtime.InteropServices;
using System.Windows;

namespace OwOWinDeployer.App.Services.Sys;

/// <summary>One key of the drawn keyboard. <paramref name="Id"/> is its scan code (+0x100 for E0, +0x200 for E1
/// keys), which names a position, not a letter. Bounds are in key units; <paramref name="Extra"/> is the second
/// part of the L-shaped ISO Enter key. A null legend means "ask the current keyboard layout".</summary>
public sealed record KeyCap(int Id, Rect Bounds, string? Legend, bool IsModifier, Rect? Extra = null);

/// <summary>The key positions of a laptop keyboard, in its ANSI (US) or ISO (European) form.</summary>
public static class KeyMap
{
    public const double Width = 15, Height = 6;

    /// <summary>The key next to the left Shift that only ISO keyboards have.</summary>
    public const int IsoOnlyKey = 0x56;

    public static IReadOnlyList<KeyCap> Build(bool iso)
    {
        var keys = new List<KeyCap>(80);
        void Key(int id, double x, double y, string? legend = null, double w = 1, double h = 1, bool modifier = false)
            => keys.Add(new KeyCap(id, new Rect(x, y, w, h), legend, modifier));
        void Row(double x, double y, int firstId, int count) { for (var i = 0; i < count; i++) Key(firstId + i, x + i, y); }

        Key(0x01, 0, 0, "Esc", modifier: true);
        for (var i = 0; i < 12; i++) Key(i < 10 ? 0x3B + i : 0x57 + i - 10, 1 + i, 0, $"F{i + 1}", modifier: true);
        Key(0x137, 13, 0, "Prt", modifier: true); Key(0x153, 14, 0, "Del", modifier: true);

        Key(0x29, 0, 1); Row(1, 1, 0x02, 12); Key(0x0E, 13, 1, "⌫", 2, modifier: true);
        Key(0x0F, 0, 2, "Tab", 1.5, modifier: true); Row(1.5, 2, 0x10, 12);
        Key(0x3A, 0, 3, "Caps", 1.75, modifier: true); Row(1.75, 3, 0x1E, 11);
        if (iso)
        {
            Key(0x2B, 12.75, 3);
            keys.Add(new KeyCap(0x1C, new Rect(13.75, 2, 1.25, 2), "⏎", true, new Rect(13.5, 2, 1.5, 1)));
            Key(0x2A, 0, 4, "Shift", 1.25, modifier: true); Key(IsoOnlyKey, 1.25, 4);
        }
        else
        {
            Key(0x2B, 13.5, 2, w: 1.5);
            Key(0x1C, 12.75, 3, "Enter", 2.25, modifier: true);
            Key(0x2A, 0, 4, "Shift", 2.25, modifier: true);
        }
        Row(2.25, 4, 0x2C, 10); Key(0x36, 12.25, 4, "Shift", 2.75, modifier: true);

        Key(0x1D, 0, 5, "Ctrl", 1.25, modifier: true); Key(0x15B, 1.25, 5, "Win", 1.25, modifier: true); Key(0x38, 2.5, 5, "Alt", 1.25, modifier: true);
        Key(0x39, 3.75, 5, "", 5.75);
        Key(0x138, 9.5, 5, iso ? "AltGr" : "Alt", 1.25, modifier: true); Key(0x11D, 10.75, 5, "Ctrl", 1.25, modifier: true);
        Key(0x14B, 12, 5, "←", modifier: true); Key(0x14D, 14, 5, "→", modifier: true);
        Key(0x148, 13, 5, "↑", h: 0.5, modifier: true); Key(0x150, 13, 5.5, "↓", h: 0.5, modifier: true);
        return keys;
    }

    /// <summary>The key that stands for <paramref name="id"/> on this small keyboard: digits of the number pad are
    /// shown on the number row, and Home, End, Page Up and Page Down on the arrows they share a cap with on laptops.
    /// Other keys the board lacks keep their id and are simply not shown.</summary>
    public static int Shown(int id) => id switch
    {
        0x4F or 0x50 or 0x51 => id - 0x4F + 0x02,   // 1 2 3
        0x4B or 0x4C or 0x4D => id - 0x4B + 0x05,   // 4 5 6
        0x47 or 0x48 or 0x49 => id - 0x47 + 0x08,   // 7 8 9
        0x52 => 0x0B,                               // 0
        0x11C => 0x1C,                              // Enter
        0x147 => 0x14B, 0x14F => 0x14D, 0x149 => 0x148, 0x151 => 0x150,
        0x15C => 0x15B,                             // right Windows key
        _ => id,
    };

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
