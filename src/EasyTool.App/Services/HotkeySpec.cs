using System;
using System.Collections.Generic;
using System.Globalization;

namespace EasyTool.App.Services;

/// <summary>
/// 触发键描述：把 "J" / "Ctrl+3" / "F1" / "X1" / "中键" 这类文本解析成
/// 「修饰符 + 虚拟键」或「鼠标键」，供全局钩子做匹配。
/// </summary>
public readonly struct HotkeySpec
{
    public const int ModCtrl = 1;
    public const int ModAlt = 2;
    public const int ModShift = 4;

    /// <summary>鼠标键：0 不是鼠标，1 = 侧键 1，2 = 侧键 2，3 = 中键。</summary>
    public readonly int MouseButton;

    public readonly int Modifiers;

    /// <summary>Win32 虚拟键码（鼠标键时为 0）。</summary>
    public readonly int Vk;

    public HotkeySpec(int modifiers, int vk, int mouseButton)
    {
        Modifiers = modifiers;
        Vk = vk;
        MouseButton = mouseButton;
    }

    public bool IsMouse => MouseButton != 0;

    public bool IsValid => IsMouse || Vk != 0;

    public static bool TryParse(string? text, out HotkeySpec spec)
    {
        spec = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;

        int mods = 0;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].Trim().ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    mods |= ModCtrl;
                    break;
                case "alt":
                    mods |= ModAlt;
                    break;
                case "shift":
                    mods |= ModShift;
                    break;
                default:
                    return false;
            }
        }

        var key = parts[^1].Trim();
        var upper = key.ToUpperInvariant();

        if (upper is "X1" or "侧键1" or "侧键一")
        {
            spec = new HotkeySpec(mods, 0, 1);
            return true;
        }

        if (upper is "X2" or "侧键2" or "侧键二")
        {
            spec = new HotkeySpec(mods, 0, 2);
            return true;
        }

        if (key is "中键" || upper is "MMB" or "MBUTTON")
        {
            spec = new HotkeySpec(mods, 0, 3);
            return true;
        }

        int vk = ToVirtualKey(key);
        if (vk == 0) return false;

        spec = new HotkeySpec(mods, vk, 0);
        return true;
    }

    /// <summary>把单个按键文本转成虚拟键码，认不出来返回 0。</summary>
    public static int ToVirtualKey(string key)
    {
        if (string.IsNullOrEmpty(key)) return 0;

        if (key.Length == 1)
        {
            char c = key[0];
            if (c >= 'a' && c <= 'z') return 'A' + (c - 'a');
            if (c >= 'A' && c <= 'Z') return c;
            if (c >= '0' && c <= '9') return c;

            return c switch
            {
                ' ' => 0x20,
                '-' => 0xBD,
                '=' => 0xBB,
                '[' => 0xDB,
                ']' => 0xDD,
                '\\' => 0xDC,
                ';' => 0xBA,
                '\'' => 0xDE,
                ',' => 0xBC,
                '.' => 0xBE,
                '/' => 0xBF,
                '`' => 0xC0,
                _ => 0
            };
        }

        var u = key.ToUpperInvariant();
        if (NamedKeys.TryGetValue(u, out int named)) return named;

        if (u.Length >= 2 && u[0] == 'F' && int.TryParse(u[1..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int fn)
            && fn >= 1 && fn <= 24)
        {
            return 0x70 + fn - 1;
        }

        return 0;
    }

    private static readonly Dictionary<string, int> NamedKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ESC"] = 0x1B,
        ["ESCAPE"] = 0x1B,
        ["TAB"] = 0x09,
        ["ENTER"] = 0x0D,
        ["RETURN"] = 0x0D,
        ["SPACE"] = 0x20,
        ["空格"] = 0x20,
        ["BACKSPACE"] = 0x08,
        ["BS"] = 0x08,
        ["INSERT"] = 0x2D,
        ["DELETE"] = 0x2E,
        ["HOME"] = 0x24,
        ["END"] = 0x23,
        ["PAGEUP"] = 0x21,
        ["PAGEDOWN"] = 0x22,
        ["UP"] = 0x26,
        ["DOWN"] = 0x28,
        ["LEFT"] = 0x25,
        ["RIGHT"] = 0x27,
        ["上"] = 0x26,
        ["下"] = 0x28,
        ["左"] = 0x25,
        ["右"] = 0x27,
        ["CAPS"] = 0x14,
        ["CAPSLOCK"] = 0x14,
        ["NUMLOCK"] = 0x90,
        ["PRINTSCREEN"] = 0x2C,
        ["PAUSE"] = 0x13,
        ["APPS"] = 0x5D,
    };

    /// <summary>把修饰符位映射成日志/提示用的文字。</summary>
    public string ModifierText =>
        (Modifiers & ModCtrl) != 0 ? "Ctrl+" : string.Empty;

    public override string ToString()
    {
        var mods = string.Empty;
        if ((Modifiers & ModCtrl) != 0) mods += "Ctrl+";
        if ((Modifiers & ModAlt) != 0) mods += "Alt+";
        if ((Modifiers & ModShift) != 0) mods += "Shift+";

        if (MouseButton == 1) return mods + "X1";
        if (MouseButton == 2) return mods + "X2";
        if (MouseButton == 3) return mods + "中键";

        return mods + KeyText(Vk);
    }

    public static string KeyText(int vk)
    {
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();
        if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
        if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x70 + 1);

        return vk switch
        {
            0x1B => "Esc",
            0x09 => "Tab",
            0x0D => "Enter",
            0x20 => "Space",
            0x08 => "Backspace",
            0x2D => "Insert",
            0x2E => "Delete",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "PageUp",
            0x22 => "PageDown",
            0x26 => "Up",
            0x28 => "Down",
            0x25 => "Left",
            0x27 => "Right",
            0x14 => "CapsLock",
            0x90 => "NumLock",
            0x2C => "PrintScreen",
            0x13 => "Pause",
            0x5D => "Apps",
            0xBD => "-",
            0xBB => "=",
            0xDB => "[",
            0xDD => "]",
            0xDC => "\\",
            0xBA => ";",
            0xDE => "'",
            0xBC => ",",
            0xBE => ".",
            0xBF => "/",
            0xC0 => "`",
            _ => "VK" + vk
        };
    }
}
