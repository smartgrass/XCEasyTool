using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using EasyTool.Core.Models;

namespace EasyTool.App.Services;

/// <summary>
/// 点键的「模拟键」：在每个点键的屏幕坐标旁悬浮一颗小键帽（只显示键，黑底半透明）。
/// 平时完全点击穿透，只有进入编辑模式才可拖；拖动直接改坐标，不做显示偏移。
/// </summary>
public static class FloatingKeys
{
    private const int SmCxVirtualScreen = 78;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private static readonly Dictionary<string, FloatingKeyWindow> Windows = new(StringComparer.Ordinal);

    private static List<ClickPoint> _points = new();
    private static bool _enabled;
    private static bool _editable;
    private static double _opacity = 1.0;
    private static string? _skipId;
    private static Action<ClickPoint>? _onMoved;

    private static FloatingKeyWindow? _draft;
    private static Action<int, int>? _onDraftMoved;

    /// <summary>物理像素 → DIP 的比例（与涟漪窗口同一算法）。</summary>
    public static double Scale
    {
        get
        {
            int px = GetSystemMetrics(SmCxVirtualScreen);
            double dip = SystemParameters.VirtualScreenWidth;
            return px > 0 && dip > 1 ? px / dip : 1.0;
        }
    }

    /// <summary>按当前点键与开关重建悬浮键（会切到 UI 线程）。</summary>
    /// <param name="editable">是否处于编辑模式：只有编辑模式才拦点击、才能拖。</param>
    /// <param name="opacity">整体透明度（0.3–1.0）。</param>
    /// <param name="skipId">正在编辑弹层里的那颗点键，先不显示，避免和草稿键帽重影。</param>
    public static void Refresh(List<ClickPoint> points, bool enabled, bool editable, double opacity, string? skipId,
        Action<ClickPoint> onMoved)
    {
        var app = Application.Current;
        if (app == null) return;

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(new Action(() => Refresh(points, enabled, editable, opacity, skipId, onMoved)));
            return;
        }

        _points = points;
        _enabled = enabled;
        _editable = editable;
        _opacity = Math.Clamp(opacity <= 0 ? 1 : opacity, 0.3, 1.0);
        _skipId = skipId;
        _onMoved = onMoved;
        Sync();
    }

    /// <summary>只改透明度（设置里拖滑块时实时预览）。</summary>
    public static void SetOpacity(double opacity)
    {
        var app = Application.Current;
        if (app == null) return;

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(new Action(() => SetOpacity(opacity)));
            return;
        }

        _opacity = Math.Clamp(opacity, 0.3, 1.0);

        foreach (var w in Windows.Values) w.SetOpacity(_opacity);
        _draft?.SetOpacity(_opacity);
    }

    /// <summary>全部撤掉（关开关、退出前用）。</summary>
    public static void HideAll()
    {
        _enabled = false;
        var app = Application.Current;
        if (app == null) return;

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(new Action(HideAll));
            return;
        }

        foreach (var w in Windows.Values) w.CloseQuiet();
        Windows.Clear();
        HideDraft();
    }

    /// <summary>是否正在显示草稿键帽（新建/编辑弹层里那颗）。</summary>
    public static bool HasDraft => _draft != null;

    // ---------------------------------------------------------------- 草稿键帽

    /// <summary>新建或编辑点键时，在屏幕上放一颗可直接拖的键帽；拖动的坐标实时回调。</summary>
    public static void ShowDraft(string key, int x, int y, Action<int, int> onMoved)
    {
        var app = Application.Current;
        if (app == null) return;

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(new Action(() => ShowDraft(key, x, y, onMoved)));
            return;
        }

        _onDraftMoved = onMoved;

        if (_draft == null)
        {
            _draft = new FloatingKeyWindow(live: true);
            _draft.Moved += OnDraftMoved;
            _draft.ShowNoActivate();
        }

        _draft.SetKey(key);
        _draft.SetEditable(true);
        _draft.SetOpacity(_opacity);
        _draft.SetPosition(x, y);
    }

    /// <summary>弹层里的键名或坐标被手改时同步到草稿键帽。</summary>
    public static void UpdateDraft(string? key, int? x, int? y)
    {
        if (_draft == null) return;

        var app = Application.Current;
        if (app == null) return;

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(new Action(() => UpdateDraft(key, x, y)));
            return;
        }

        if (key != null) _draft.SetKey(key);
        if (x.HasValue && y.HasValue) _draft.SetPosition(x.Value, y.Value);
    }

    public static void HideDraft()
    {
        if (_draft == null) return;

        var app = Application.Current;
        if (app == null) return;

        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(new Action(HideDraft));
            return;
        }

        var draft = _draft;
        _draft = null;
        _onDraftMoved = null;
        draft.Moved -= OnDraftMoved;
        draft.CloseQuiet();
    }

    private static void OnDraftMoved(int x, int y) => _onDraftMoved?.Invoke(x, y);

    // ---------------------------------------------------------------- 内部

    private static void Sync()
    {
        if (!_enabled)
        {
            foreach (var w in Windows.Values) w.CloseQuiet();
            Windows.Clear();
            return;
        }

        var live = new HashSet<string>(StringComparer.Ordinal);

        foreach (var point in _points.Where(p => p.Enabled))
        {
            if (point.Id == _skipId) continue;

            live.Add(point.Id);

            if (!Windows.TryGetValue(point.Id, out var window))
            {
                window = new FloatingKeyWindow(live: false);
                window.Moved += (x, y) => OnMovedByUser(point, x, y);
                Windows[point.Id] = window;
                window.ShowNoActivate();
            }

            window.SetEditable(_editable);
            window.SetOpacity(_opacity);
            window.Apply(point);
        }

        foreach (var id in Windows.Keys.Where(k => !live.Contains(k)).ToList())
        {
            Windows[id].CloseQuiet();
            Windows.Remove(id);
        }
    }

    private static void OnMovedByUser(ClickPoint point, int x, int y)
    {
        point.X = x;
        point.Y = y;
        _onMoved?.Invoke(point);
    }
}

/// <summary>一颗悬浮键帽：只有键名、黑底半透明；平时点击穿透，编辑模式才拦点击并可拖。</summary>
internal sealed class FloatingKeyWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTransparent = 0x00000020;

    private const int WmMouseMove = 0x0200;
    private const int WmLButtonDown = 0x0201;
    private const int WmLButtonUp = 0x0202;

    /// <summary>键帽中心对准坐标点，所以窗口只要以点为中心摆。</summary>
    private const int OffsetX = 0;
    private const int OffsetY = 0;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr SetCapture(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    /// <summary>拖动后的屏幕坐标（物理像素）。live=true 时拖动过程中持续触发。</summary>
    public event Action<int, int>? Moved;

    private readonly bool _live;
    private readonly Border _shell;
    private readonly TextBlock _capText;

    
    private string _key = string.Empty;
    private IntPtr _handle;
    private bool _editable;
    private int _x;
    private int _y;

    private bool _pressed;
    private bool _dragged;
    private POINT _pressCursor;
    private double _pressLeft;
    private double _pressTop;

    public FloatingKeyWindow(bool live)
    {
        _live = live;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Manual;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SnapsToDevicePixels = true;

        _capText = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 16,
            LineHeight = 16,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };

        _shell = new Border
        {
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 1, 4, 1),
            MinWidth = 20,
            Child = _capText,
            Background = new SolidColorBrush(Color.FromArgb(148, 0, 0, 0)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(41, 255, 255, 255)),
            Effect = new DropShadowEffect
            {
                BlurRadius = 10,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.35,
                Color = Colors.Black
            }
        };

        Content = _shell;

        SizeChanged += (_, _) => Place();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        try
        {
            _handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (_handle == IntPtr.Zero) return;

            ApplyExStyle();

            // 直接用窗口消息处理鼠标：NOACTIVATE 窗口走 WPF 输入时第一次点击会被吞掉
            var source = System.Windows.Interop.HwndSource.FromHwnd(_handle);
            source?.AddHook(WndProc);
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>编辑模式：去掉 WS_EX_TRANSPARENT 才能接住鼠标；平时加上，点击直接落到下面的窗口。</summary>
    private void ApplyExStyle()
    {
        if (_handle == IntPtr.Zero) return;

        try
        {
            int style = GetWindowLong(_handle, GwlExStyle) | WsExNoActivate | WsExToolWindow;
            style = _editable ? style & ~WsExTransparent : style | WsExTransparent;
            SetWindowLong(_handle, GwlExStyle, style);
        }
        catch
        {
            // 忽略
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (!_editable) return IntPtr.Zero;

        switch (msg)
        {
            case WmMouseMove:
                if (_pressed) DragTo();
                break;

            case WmLButtonDown:
                StartPress(hwnd);
                handled = true;
                break;

            case WmLButtonUp:
                EndPress();
                handled = true;
                break;
        }

        return IntPtr.Zero;
    }

    private void StartPress(IntPtr hwnd)
    {
        _pressed = true;
        _dragged = false;
        GetCursorPos(out _pressCursor);
        _pressLeft = Left;
        _pressTop = Top;
        SetCapture(hwnd);
    }

    private void DragTo()
    {
        if (!GetCursorPos(out var now)) return;

        double dx = now.X - _pressCursor.X;
        double dy = now.Y - _pressCursor.Y;

        if (!_dragged && Math.Abs(dx) + Math.Abs(dy) < 4) return;
        _dragged = true;

        double scale = FloatingKeys.Scale;
        double left = _pressLeft + dx / scale;
        double top = _pressTop + dy / scale;

        // 别拖出屏幕（否则算出来的坐标会跑到屏幕外）
        double maxLeft = SystemParameters.VirtualScreenWidth - ActualWidth;
        double maxTop = SystemParameters.VirtualScreenHeight - ActualHeight;
        Left = Math.Max(0, Math.Min(maxLeft, left));
        Top = Math.Max(0, Math.Min(maxTop, top));

        if (_live) RaiseMoved();
    }

    private void EndPress()
    {
        if (!_pressed) return;
        _pressed = false;
        ReleaseCapture();

        if (!_dragged) return;

        SetPosition(CurrentX(), CurrentY(), keepWindow: true);
        if (!_live) RaiseMoved();
    }

    /// <summary>窗口中心对应的屏幕坐标（物理像素）：以键帽中心为准。</summary>
    private int CurrentX() => Math.Max(0, (int)Math.Round((Left + ActualWidth / 2) * FloatingKeys.Scale));

    private int CurrentY() => Math.Max(0, (int)Math.Round((Top + ActualHeight / 2) * FloatingKeys.Scale));

    public void SetOpacity(double opacity) => Opacity = Math.Clamp(opacity, 0.3, 1.0);

    private void RaiseMoved() => Moved?.Invoke(CurrentX(), CurrentY());

    public void SetEditable(bool editable)
    {
        if (_editable == editable) return;
        _editable = editable;
        ApplyExStyle();
        ApplyLook();
    }

    public void SetKey(string? key)
    {
        var text = string.IsNullOrWhiteSpace(key) ? "?" : key.Trim();
        if (_key == text) return;
        _key = text;
        _capText.Text = text;
        FitContent();
    }

    public void Apply(ClickPoint point)
    {
        SetKey(point.Key);
        SetPosition(point.X, point.Y);
    }

    public void SetPosition(int x, int y, bool keepWindow = false)
    {
        _x = x;
        _y = y;
        if (!keepWindow) Place();
    }

    private void ApplyLook()
    {
        // 黑底半透明固定；编辑模式加一圈虚线感的亮边，提示可拖
        _shell.BorderBrush = new SolidColorBrush(_editable
            ? Color.FromArgb(168, 255, 255, 255)
            : Color.FromArgb(41, 255, 255, 255));
        _shell.Cursor = _editable ? Cursors.SizeAll : Cursors.Arrow;
    }

    /// <summary>按内容算窗口大小（SizeToContent 会多留一圈空白）。</summary>
    private void FitContent()
    {
        _shell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _shell.DesiredSize;

        if (double.IsNaN(size.Width) || size.Width <= 0) return;

        Width = Math.Ceiling(size.Width) + 2;
        Height = Math.Ceiling(size.Height) + 2;
        Place();
    }

    private void Place()
    {
        double scale = FloatingKeys.Scale;

        double dipW = SystemParameters.VirtualScreenWidth;
        double dipH = SystemParameters.VirtualScreenHeight;
        double width = ActualWidth > 1 ? ActualWidth : 30;
        double height = ActualHeight > 1 ? ActualHeight : 22;

        // 键帽**中心**正好压在坐标点上
        double left = _x / scale - width / 2 + OffsetX / scale;
        double top = _y / scale - height / 2 + OffsetY / scale;

        // 贴着屏幕右边 / 下边的点键，把键帽收进来，别半截在屏幕外
        if (left + width > dipW - 2) left = dipW - width - 2;
        if (top + height > dipH - 2) top = dipH - height - 2;
        if (left < 2) left = 2;
        if (top < 2) top = 2;

        Left = left;
        Top = top;
    }

    public void ShowNoActivate()
    {
        try
        {
            Show();
            AfterShow();
        }
        catch
        {
            // 忽略
        }
    }

    private void AfterShow()
    {
        ApplyExStyle();
        ApplyLook();
    }

    public void CloseQuiet()
    {
        try { Close(); }
        catch { /* 忽略 */ }
    }
}

