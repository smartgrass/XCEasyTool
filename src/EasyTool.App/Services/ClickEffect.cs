using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace EasyTool.App.Services;

/// <summary>
/// 点击的视觉反馈：一条铺满屏幕、鼠标穿透的透明置顶窗口，
/// 每次点击在目标点扩散一圈涟漪，方便确认「到底点到了哪」。
/// </summary>
public static class ClickEffect
{
    /// <summary>设置里的「点击时显示反馈」。</summary>
    public static volatile bool Enabled = true;

    private static readonly object Gate = new();
    private static ClickEffectWindow? _window;

    /// <summary>在屏幕物理坐标 (x, y) 处闪一个圆环。</summary>
    public static void Pulse(int x, int y)
    {
        if (!Enabled) return;

        var app = Application.Current;
        if (app == null) return;

        try
        {
            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                lock (Gate)
                {
                    _window ??= new ClickEffectWindow();
                    _window.Pulse(x, y);
                }
            }));
        }
        catch
        {
            // 反馈是装饰性的，出错就安静跳过
        }
    }
}

/// <summary>承载涟漪的透明窗口（不抢焦点、不挡鼠标）。</summary>
internal sealed class ClickEffectWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    private readonly Canvas _canvas;
    private readonly double _scale;
    private readonly double _originX;
    private readonly double _originY;

    public ClickEffectWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        Width = Math.Max(1, SystemParameters.VirtualScreenWidth);
        Height = Math.Max(1, SystemParameters.VirtualScreenHeight);
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;

        _canvas = new Canvas { IsHitTestVisible = false, Background = Brushes.Transparent };
        Content = _canvas;

        // 物理像素 → DIP 的比例：虚拟屏像素宽 ÷ 虚拟屏 DIP 宽
        int pxWidth = GetSystemMetrics(SmCxVirtualScreen);
        double dipWidth = SystemParameters.VirtualScreenWidth;
        _scale = pxWidth > 0 && dipWidth > 1 ? pxWidth / dipWidth : 1.0;

        _originX = SystemParameters.VirtualScreenLeft;
        _originY = SystemParameters.VirtualScreenTop;

        var owner = Application.Current?.MainWindow;
        if (owner != null && !ReferenceEquals(owner, this)) Owner = owner;

        SourceInitialized += (_, _) => MakeClickThrough();
        IsVisibleChanged += (_, _) => { };
    }

    private void MakeClickThrough()
    {
        try
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;

            int exStyle = GetWindowLong(handle, GwlExStyle);
            exStyle |= WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow;
            SetWindowLong(handle, GwlExStyle, exStyle);
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>在屏幕物理坐标处闪一个圆环。</summary>
    public void Pulse(int px, int py)
    {
        if (!IsVisible)
        {
            try { Show(); }
            catch { return; }
        }

        double x = px / _scale - _originX;
        double y = py / _scale - _originY;

        const double size = 22;
        var ring = new Ellipse
        {
            Width = size,
            Height = size,
            StrokeThickness = 2.4,
            Stroke = new SolidColorBrush(Color.FromRgb(0x4C, 0x8D, 0xFF)),
            Fill = new SolidColorBrush(Color.FromArgb(46, 0x4C, 0x8D, 0xFF)),
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1, 1),
            Opacity = 0.95
        };

        Canvas.SetLeft(ring, x - size / 2);
        Canvas.SetTop(ring, y - size / 2);
        _canvas.Children.Add(ring);

        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };

        var grow = new DoubleAnimation(1.0, 2.6, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease };
        grow.Completed += (_, _) => _canvas.Children.Remove(ring);

        var fade = new DoubleAnimation(0.95, 0.0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease };

        if (ring.RenderTransform is ScaleTransform scale)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow.Clone());
        }

        ring.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>关掉反馈时把窗口藏起来。</summary>
    public void Park()
    {
        try { Hide(); }
        catch { /* 忽略 */ }
    }
}
