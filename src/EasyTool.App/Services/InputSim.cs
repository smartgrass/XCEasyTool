using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace EasyTool.App.Services;

/// <summary>
/// 往系统里发按键与鼠标事件（脚本执行、宏回放都走这里）。
/// 坐标一律是屏幕物理像素。
/// </summary>
public static class InputSim
{
    private const uint KeyUpFlag = 0x0002;
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint MouseRightDown = 0x0008;
    private const uint MouseRightUp = 0x0010;
    private const uint MouseMiddleDown = 0x0020;
    private const uint MouseMiddleUp = 0x0040;
    private const uint MouseXDown = 0x0080;
    private const uint MouseXUp = 0x0100;
    private const uint MouseWheel = 0x0800;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte vk, byte scan, uint flags, IntPtr extra);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    public static (int X, int Y) CursorPosition() => GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0);

    public static void MoveTo(int x, int y) => SetCursorPos(x, y);

    /// <summary>按键文本（Ctrl+V / F5 / Enter）→ 真的按一次。</summary>
    public static bool SendKeyText(string? text)
    {
        if (!HotkeySpec.TryParse(text, out var spec) || !spec.IsValid) return false;
        if (spec.IsMouse) return false;

        var mods = new byte[]
        {
            (spec.Modifiers & HotkeySpec.ModCtrl) != 0 ? (byte)0x11 : (byte)0,
            (spec.Modifiers & HotkeySpec.ModAlt) != 0 ? (byte)0x12 : (byte)0,
            (spec.Modifiers & HotkeySpec.ModShift) != 0 ? (byte)0x10 : (byte)0
        };

        foreach (var mod in mods)
        {
            if (mod != 0) keybd_event(mod, 0, 0, IntPtr.Zero);
        }

        KeyDown(spec.Vk);
        Thread.Sleep(18);
        KeyUp(spec.Vk);

        for (int i = mods.Length - 1; i >= 0; i--)
        {
            if (mods[i] != 0) keybd_event(mods[i], 0, KeyUpFlag, IntPtr.Zero);
        }

        return true;
    }

    public static void KeyDown(int vk) => keybd_event((byte)vk, (byte)MapVirtualKey((uint)vk, 0), 0, IntPtr.Zero);

    public static void KeyUp(int vk) => keybd_event((byte)vk, (byte)MapVirtualKey((uint)vk, 0), KeyUpFlag, IntPtr.Zero);

    /// <summary>按下鼠标（先移动光标）。</summary>
    public static void MouseDown(int x, int y, string button)
    {
        SetCursorPos(x, y);
        mouse_event(DownFlag(button), 0, 0, button is "x1" or "x2" ? XButtonData(button) : 0, IntPtr.Zero);
    }

    public static void MouseUp(int x, int y, string button)
    {
        SetCursorPos(x, y);
        mouse_event(UpFlag(button), 0, 0, button is "x1" or "x2" ? XButtonData(button) : 0, IntPtr.Zero);
    }

    /// <summary>在一点上完整点一次（含按下与抬起）。</summary>
    public static void Click(int x, int y, string button, int count = 1, int intervalMs = 80)
    {
        for (int i = 0; i < Math.Max(1, count); i++)
        {
            ClickEffect.Pulse(x, y);

            MouseDown(x, y, button);
            Thread.Sleep(12);
            MouseUp(x, y, button);

            if (button == "double")
            {
                Thread.Sleep(35);
                MouseDown(x, y, "left");
                Thread.Sleep(12);
                MouseUp(x, y, "left");
            }

            if (i < count - 1) Thread.Sleep(Math.Max(20, intervalMs));
        }
    }

    public static void Wheel(int x, int y, int delta)
    {
        SetCursorPos(x, y);
        mouse_event(MouseWheel, 0, 0, (uint)delta, IntPtr.Zero);
    }

    private static uint DownFlag(string button) => button switch
    {
        "right" => MouseRightDown,
        "middle" => MouseMiddleDown,
        "x1" or "x2" => MouseXDown,
        _ => MouseLeftDown
    };

    private static uint UpFlag(string button) => button switch
    {
        "right" => MouseRightUp,
        "middle" => MouseMiddleUp,
        "x1" or "x2" => MouseXUp,
        _ => MouseLeftUp
    };

    private static uint XButtonData(string button) => (uint)(button == "x2" ? 2 : 1) << 16;
}

