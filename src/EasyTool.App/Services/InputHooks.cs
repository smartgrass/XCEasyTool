using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using EasyTool.Core.Models;
using EasyTool.Core.Storage;

namespace EasyTool.App.Services;

/// <summary>
/// 全局键盘 / 鼠标低级钩子：把点键的触发键挂在系统上，
/// 只要 EasyTool 在跑就生效（不管当前停在哪个页面、窗口是不是最小化）。
/// </summary>
public sealed class InputHooks : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_XBUTTONDOWN = 0x020B;
    private const int WM_XBUTTONUP = 0x020C;

    private const uint LlkhfInjected = 0x10;
    private const uint LlmhfInjected = 0x01;

    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkShift = 0x10;
    private const int VkF9 = 0x78;
    private const int VkF10 = 0x79;
    private const int VkF12 = 0x7B;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    private static readonly Lazy<InputHooks> Lazy = new(() => new InputHooks());
    public static InputHooks Instance => Lazy.Value;

    // 钩子回调必须由字段持有，否则会被回收
    private readonly HookProc _keyboardProc;
    private readonly HookProc _mouseProc;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;

    private volatile Dictionary<(int Mods, int Vk), ClickPoint> _keyBindings = new();
    private volatile Dictionary<int, ClickPoint> _mouseBindings = new();
    private volatile bool _enabled;
    private volatile bool _restoreCursor = true;
    private volatile int _delayMs = 20;
    private volatile int _stopVk = VkF12;
    private volatile int _stopMods;
    private volatile bool _allowSingleKey = true;

    // ---- 宏录制状态 ----
    private readonly object _recordLock = new();
    private readonly List<MacroEvent> _recorded = new();
    private System.Diagnostics.Stopwatch? _recordWatch;
    private volatile bool _recording;

    private InputHooks()
    {
        _keyboardProc = KeyboardCallback;
        _mouseProc = MouseCallback;
    }

    /// <summary>F12 急停被按下。</summary>
    public event Action? StopRequested;

    /// <summary>F9 被按下（开始 / 结束录制）。</summary>
    public event Action? RecordToggleRequested;

    /// <summary>F10 被按下（结束录制）。</summary>
    public event Action? RecordStopRequested;

    /// <summary>录制过程中每记下一条事件就发一次（参数是已录条数）。</summary>
    public event Action<int>? RecordStepAdded;

    /// <summary>某个点键被触发（参数是点键本身，方便界面刷新状态）。</summary>
    public event Action<ClickPoint>? Triggered;

    public bool Installed { get; private set; }

    // ================================================================ 宏录制

    public bool IsRecording => _recording;

    /// <summary>已录到的条数。</summary>
    public int RecordedCount
    {
        get
        {
            lock (_recordLock) return _recorded.Count;
        }
    }

    public void StartRecording()
    {
        lock (_recordLock)
        {
            _recorded.Clear();
            _recordWatch = System.Diagnostics.Stopwatch.StartNew();
            _recording = true;
        }
    }

    /// <summary>结束录制，返回事件列表与总时长（毫秒）。</summary>
    public List<MacroEvent> StopRecording(out int durationMs)
    {
        lock (_recordLock)
        {
            _recording = false;
            durationMs = (int)(_recordWatch?.ElapsedMilliseconds ?? 0);
            _recordWatch?.Stop();
            _recordWatch = null;

            var list = _recorded.OrderBy(e => e.T).ToList();
            _recorded.Clear();
            return list;
        }
    }

    private void CaptureEvent(MacroEvent e)
    {
        if (!_recording) return;

        int count;
        lock (_recordLock)
        {
            if (!_recording || _recordWatch == null) return;
            e.T = (int)_recordWatch.ElapsedMilliseconds;
            _recorded.Add(e);
            count = _recorded.Count;
        }

        RecordStepAdded?.Invoke(count);
    }

    public void Install()
    {
        if (Installed) return;

        try
        {
            var module = GetModuleHandle(null);
            _keyboardHook = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, module, 0);
            _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, module, 0);
            Installed = _keyboardHook != IntPtr.Zero || _mouseHook != IntPtr.Zero;

            if (_keyboardHook == IntPtr.Zero)
                Log.Warn("键盘钩子安装失败，错误码 " + Marshal.GetLastWin32Error());
            if (_mouseHook == IntPtr.Zero)
                Log.Warn("鼠标钩子安装失败，错误码 " + Marshal.GetLastWin32Error());
        }
        catch (Exception ex)
        {
            Log.Warn("安装全局钩子失败", ex);
        }
    }

    /// <summary>按当前点键列表和总开关刷新绑定（数据一变就调一次）。</summary>
    public void Refresh(IEnumerable<ClickPoint> points, bool enabled, bool restoreCursor, int delayMs,
                        string? stopKey = null, bool allowSingleKey = true, bool showClickEffect = true)
    {
        var keyboard = new Dictionary<(int, int), ClickPoint>();
        var mouse = new Dictionary<int, ClickPoint>();

        foreach (var point in points)
        {
            if (!point.Enabled) continue;
            if (!HotkeySpec.TryParse(point.Key, out var spec) || !spec.IsValid) continue;

            if (spec.IsMouse)
            {
                mouse[spec.MouseButton] = point;
            }
            else
            {
                // 「允许单键」关掉后，只收带 Ctrl / Alt / Shift 的组合键
                if (!allowSingleKey && spec.Modifiers == 0) continue;
                keyboard[(spec.Modifiers, spec.Vk)] = point;
            }
        }

        // 急停键：留空或解析不出来时退回 F12
        int stopVk = VkF12;
        int stopMods = 0;
        if (!string.IsNullOrWhiteSpace(stopKey)
            && HotkeySpec.TryParse(stopKey!, out var stopSpec)
            && stopSpec.IsValid && !stopSpec.IsMouse)
        {
            stopVk = stopSpec.Vk;
            stopMods = stopSpec.Modifiers;
        }

        _keyBindings = keyboard;
        _mouseBindings = mouse;
        _enabled = enabled;
        _restoreCursor = restoreCursor;
        _delayMs = Math.Clamp(delayMs, 0, 2000);
        _stopVk = stopVk;
        _stopMods = stopMods;
        _allowSingleKey = allowSingleKey;

        ClickEffect.Enabled = showClickEffect;
    }

    private IntPtr KeyboardCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
                int vk = (int)info.VkCode;
                bool injected = (info.Flags & LlkhfInjected) != 0;
                bool down = wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN;
                bool up = wParam == WM_KEYUP || wParam == WM_SYSKEYUP;

                // ---- 宏录制（只记真实输入，避开自己注入的事件）----
                bool isControlKey = vk is VkF9 or VkF10 || (vk == _stopVk && CurrentModifiers() == _stopMods);
                if (_recording && !injected && !isControlKey && (down || up))
                {
                    CaptureEvent(new MacroEvent
                    {
                        Kind = down ? "keydown" : "keyup",
                        Vk = vk
                    });
                }

                if (down)
                {
                    int mods = CurrentModifiers();

                    if (vk == _stopVk && mods == _stopMods)
                    {
                        StopRequested?.Invoke();
                    }
                    else if (vk == VkF9)
                    {
                        RecordToggleRequested?.Invoke();
                    }
                    else if (vk == VkF10)
                    {
                        RecordStopRequested?.Invoke();
                    }
                    else if (_enabled)
                    {
                        if (_keyBindings.TryGetValue((mods, vk), out var point)) Fire(point);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("键盘钩子处理失败", ex);
        }

        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var info = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
                bool injected = (info.Flags & LlmhfInjected) != 0;

                // ---- 宏录制：只记点击与滚轮，不记移动轨迹 ----
                if (_recording && !injected && wParam != WM_MOUSEMOVE)
                {
                    var evt = new MacroEvent { X = info.X, Y = info.Y };

                    switch ((int)wParam)
                    {
                        case WM_LBUTTONDOWN:
                            evt.Kind = "down";
                            evt.Button = "left";
                            break;
                        case WM_LBUTTONUP:
                            evt.Kind = "up";
                            evt.Button = "left";
                            break;
                        case WM_RBUTTONDOWN:
                            evt.Kind = "down";
                            evt.Button = "right";
                            break;
                        case WM_RBUTTONUP:
                            evt.Kind = "up";
                            evt.Button = "right";
                            break;
                        case WM_MBUTTONDOWN:
                            evt.Kind = "down";
                            evt.Button = "middle";
                            break;
                        case WM_MBUTTONUP:
                            evt.Kind = "up";
                            evt.Button = "middle";
                            break;
                        case WM_XBUTTONDOWN:
                        case WM_XBUTTONUP:
                            evt.Kind = (int)wParam == WM_XBUTTONDOWN ? "down" : "up";
                            evt.Button = (int)(info.MouseData >> 16) == 2 ? "x2" : "x1";
                            break;
                        case WM_MOUSEWHEEL:
                            evt.Kind = "wheel";
                            evt.Delta = (short)((info.MouseData >> 16) & 0xFFFF);
                            break;
                        default:
                            evt = null!;
                            break;
                    }

                    if (evt != null) CaptureEvent(evt);
                }

                // ---- 点键触发（侧键 / 中键）----
                if (_enabled && (wParam == WM_XBUTTONDOWN || wParam == WM_MBUTTONDOWN))
                {
                    int button = 0;

                    if (wParam == WM_MBUTTONDOWN)
                    {
                        button = 3;
                    }
                    else
                    {
                        int xButton = (int)(info.MouseData >> 16);
                        if (xButton == 1) button = 1;
                        else if (xButton == 2) button = 2;
                    }

                    if (button != 0 && _mouseBindings.TryGetValue(button, out var point))
                    {
                        int mods = CurrentModifiers();
                        if (HotkeySpec.TryParse(point.Key, out var spec) && spec.Modifiers == mods) Fire(point);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("鼠标钩子处理失败", ex);
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    /// <summary>当前按住的修饰键（Ctrl / Alt / Shift）。</summary>
    private static int CurrentModifiers()
    {
        int mods = 0;
        if ((GetAsyncKeyState(VkControl) & 0x8000) != 0) mods |= HotkeySpec.ModCtrl;
        if ((GetAsyncKeyState(VkMenu) & 0x8000) != 0) mods |= HotkeySpec.ModAlt;
        if ((GetAsyncKeyState(VkShift) & 0x8000) != 0) mods |= HotkeySpec.ModShift;
        return mods;
    }

    /// <summary>钩子里只做分发，点击动作丢到线程池，避免拖慢系统输入。</summary>
    private void Fire(ClickPoint point)
    {
        if (!_enabled) return;

        int delay = _delayMs;
        bool restore = _restoreCursor;

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                ClickEffect.Pulse(point.X, point.Y);
                MouseSim.ClickAt(point.X, point.Y, point.Button, point.Count, point.IntervalMs, delay, restore);
                Triggered?.Invoke(point);
            }
            catch (Exception ex)
            {
                Log.Warn("模拟点击失败", ex);
            }
        });
    }

    public void Dispose()
    {
        try
        {
            if (_keyboardHook != IntPtr.Zero) UnhookWindowsHookEx(_keyboardHook);
            if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        }
        catch
        {
            // 忽略
        }

        _keyboardHook = IntPtr.Zero;
        _mouseHook = IntPtr.Zero;
        Installed = false;
    }
}
