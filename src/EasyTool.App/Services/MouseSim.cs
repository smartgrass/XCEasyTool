using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace EasyTool.App.Services;

/// <summary>按坐标注入鼠标点击：光标先跳到目标点，点完按设置还原。</summary>
public static class MouseSim
{
    private const uint LeftDown = 0x0002;
    private const uint LeftUp = 0x0004;
    private const uint RightDown = 0x0008;
    private const uint RightUp = 0x0010;
    private const uint MiddleDown = 0x0020;
    private const uint MiddleUp = 0x0040;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, IntPtr extra);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    /// <summary>当前光标的物理坐标。</summary>
    public static (int X, int Y) CursorPosition()
    {
        return GetCursorPos(out var p) ? (p.X, p.Y) : (0, 0);
    }

    /// <summary>
    /// 在 (x, y) 处点击。<paramref name="button"/> 取 left / right / middle / double。
    /// </summary>
    public static void ClickAt(int x, int y, string button, int count, int intervalMs,
        int delayMs, bool restoreCursor)
    {
        if (!GetCursorPos(out var origin)) origin = new Point { X = x, Y = y };

        try
        {
            SetCursorPos(x, y);
            if (delayMs > 0) Thread.Sleep(delayMs);

            int times = Math.Max(1, count);
            for (int i = 0; i < times; i++)
            {
                var (down, up) = FlagsOf(button);
                mouse_event(down, 0, 0, 0, IntPtr.Zero);
                Thread.Sleep(button == "double" ? 12 : 8);
                mouse_event(up, 0, 0, 0, IntPtr.Zero);

                if (button == "double")
                {
                    Thread.Sleep(30);
                    mouse_event(down, 0, 0, 0, IntPtr.Zero);
                    Thread.Sleep(12);
                    mouse_event(up, 0, 0, 0, IntPtr.Zero);
                }

                if (i < times - 1) Thread.Sleep(Math.Max(10, intervalMs));
            }
        }
        finally
        {
            if (restoreCursor) SetCursorPos(origin.X, origin.Y);
        }
    }

    private static (uint Down, uint Up) FlagsOf(string? button) => button switch
    {
        "right" => (RightDown, RightUp),
        "middle" => (MiddleDown, MiddleUp),
        _ => (LeftDown, LeftUp)
    };

    /// <summary>把光标挪到指定坐标（抓取坐标时对齐用）。</summary>
    public static void MoveTo(int x, int y) => SetCursorPos(x, y);
}
