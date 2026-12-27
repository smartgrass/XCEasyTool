using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DBitmap = System.Drawing.Bitmap;
using DGraphics = System.Drawing.Graphics;
using DPixelFormat = System.Drawing.Imaging.PixelFormat;
using DImageFormat = System.Drawing.Imaging.ImageFormat;

namespace EasyTool.App.Services;

/// <summary>全屏框选截图：拖出选区后可继续调整（拖边角缩放、拖内部移动、拖空白重画），
/// 点选区下方的「完成」才真正截图；Esc 取消，双击空白处选中整屏。</summary>
public static class RegionCapture
{
    /// <summary>让用户框选一块区域；取消返回 null。</summary>
    public static BitmapSource? Capture()
    {
        var screen = System.Windows.Forms.SystemInformation.VirtualScreen;

        DBitmap shot;
        try
        {
            shot = new DBitmap(screen.Width, screen.Height, DPixelFormat.Format32bppArgb);
            // GDI+ 会按屏幕 DPI（本机 144）写分辨率，导致 WPF 按 DIP 缩小解释这张图、坐标映射跟着错位；
            // 统一标成 96 DPI，图片像素 = DIP 像素，后面裁剪和显示都不会跑偏
            shot.SetResolution(96, 96);
            using (var graphics = DGraphics.FromImage(shot))
            {
                graphics.CopyFromScreen(screen.Left, screen.Top, 0, 0, shot.Size,
                    System.Drawing.CopyPixelOperation.SourceCopy);
            }
        }
        catch
        {
            return null;
        }

        var source = ToBitmapSource(shot);
        shot.Dispose();

        EasyTool.Core.Storage.Log.Info(
            $"截图开始: 虚拟屏 {screen.Left},{screen.Top} {screen.Width}x{screen.Height} · 图 {source.PixelWidth}x{source.PixelHeight}");

        var window = new CaptureWindow(source, screen);
        window.ShowDialog();
        return window.Result;
    }

    private static BitmapSource ToBitmapSource(DBitmap bitmap)
    {
        using var memory = new System.IO.MemoryStream();
        bitmap.Save(memory, DImageFormat.Png);
        memory.Position = 0;

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = memory;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private sealed class CaptureWindow : Window
    {
        private const int SwpShowWindow = 0x0040;

        /// <summary>边角判定的容差（DIP）。</summary>
        private const double EdgeTolerance = 7;

        private readonly BitmapSource _shot;
        private readonly System.Drawing.Rectangle _screen;
        private readonly Canvas _canvas;
        private readonly Border _selection;
        private readonly Path _dim;
        private readonly Border _toolbar;
        private readonly TextBlock _sizeText;
        private readonly Button _done;
        private readonly SolidColorBrush _doneBrush = new(Color.FromRgb(0x2B, 0x6C, 0xF6));
        private readonly SolidColorBrush _doneHoverBrush = new(Color.FromRgb(0x4A, 0x84, 0xFF));

        /// <summary>「完成」按钮在画布里的可点区域（自己算，不依赖 WPF 命中测试，操作条整体不参与命中）。</summary>
        private Rect _doneRect;
        private bool _hoverDone;

        /// <summary>当前拖拽状态。</summary>
        private DragMode _mode = DragMode.None;

        /// <summary>框好的选区（画布坐标），_hasSelection 为 false 时无效。</summary>
        private Rect _rect;
        private bool _hasSelection;

        private Point _start;
        private Rect _baseRect;
        private Edge _edge = Edge.None;

        public BitmapSource? Result { get; private set; }

        [Flags]
        private enum Edge
        {
            None = 0,
            Left = 1,
            Right = 2,
            Top = 4,
            Bottom = 8
        }

        private enum DragMode
        {
            None,
            New,
            Move,
            Resize
        }

        public CaptureWindow(BitmapSource shot, System.Drawing.Rectangle screen)
        {
            _shot = shot;
            _screen = screen;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = false;
            Background = Brushes.Black;
            Cursor = Cursors.Cross;
            WindowStartupLocation = WindowStartupLocation.Manual;
            UseLayoutRounding = true;

            var root = new Grid();

            // 截图铺满整屏（与窗口同比例，Stretch=Fill 不会变形）
            root.Children.Add(new Image
            {
                Source = shot,
                Stretch = Stretch.Fill,
                SnapsToDevicePixels = true,
                IsHitTestVisible = false
            });

            // 压暗层：用 Path 挖洞（选区位置留空），选区自然露出下面那张原图——
            // 不再用 ImageBrush 的 Viewbox 去"对齐"原图，绕开图片 DPI 元数据带来的坐标错位
            _dim = new Path
            {
                Fill = new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)),
                IsHitTestVisible = false
            };
            root.Children.Add(_dim);

            _canvas = new Canvas { ClipToBounds = true };
            root.Children.Add(_canvas);

            _selection = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x2B, 0x6C, 0xF6)),
                BorderThickness = new Thickness(1.5),
                Background = Brushes.Transparent,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _canvas.Children.Add(_selection);

            // 选区下方的操作条：尺寸提示 + 「完成」，点它才真正截图
            _sizeText = new TextBlock
            {
                Foreground = Brushes.White,
                FontSize = 11.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI")
            };

            _done = new Button
            {
                Content = "完成",
                Foreground = Brushes.White,
                Background = _doneBrush,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(14, 4, 14, 4),
                FontSize = 12,
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                Focusable = false,
                Template = BuildButtonTemplate()
            };

            var bar = new StackPanel { Orientation = Orientation.Horizontal };
            bar.Children.Add(_sizeText);
            bar.Children.Add(_done);

            _toolbar = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(235, 31, 35, 41)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Child = bar,
                Visibility = Visibility.Collapsed,
                // 操作条只是个画面，命中全部由窗口自己按矩形算（WPF 里嵌在 Canvas 里的这套组合命中不稳）
                IsHitTestVisible = false
            };
            Panel.SetZIndex(_toolbar, 10);
            _canvas.Children.Add(_toolbar);

            var hint = new TextBlock
            {
                Text = "拖动框选 · 拖边角缩放 · 拖选区内部移动 · 点「完成」截图 · Esc 取消",
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(200, 31, 35, 41)),
                FontSize = 12,
                Padding = new Thickness(10, 5, 10, 5),
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI"),
                IsHitTestVisible = false
            };
            Canvas.SetLeft(hint, 24);
            Canvas.SetTop(hint, 24);
            _canvas.Children.Add(hint);

            Content = root;

            // 用 Win32 直接按物理像素铺到整个虚拟屏，绕开 DIP 换算（这正是之前"画面被放大"的根因）
            SourceInitialized += (_, _) => PlaceOnWholeScreen();

            MouseLeftButtonDown += OnDown;
            MouseMove += OnMove;
            MouseLeftButtonUp += OnUp;
            KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                Result = null;
                Close();
            };

            Loaded += (_, _) =>
            {
                ResetDim();
                Activate();
                Focus();
            };
        }

        private static ControlTemplate BuildButtonTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(4));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));

            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            presenter.SetValue(MarginProperty, new Thickness(0));
            border.AppendChild(presenter);

            return new ControlTemplate(typeof(Button)) { VisualTree = border };
        }

        private void PlaceOnWholeScreen()
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;

            SetWindowPos(handle, new IntPtr(-1), _screen.Left, _screen.Top, _screen.Width, _screen.Height,
                SwpShowWindow);

            GetWindowRect(handle, out var rect);
            EasyTool.Core.Storage.Log.Info(
                $"截图窗口: {rect.Left},{rect.Top} {rect.Right - rect.Left}x{rect.Bottom - rect.Top}");
        }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            var point = e.GetPosition(_canvas);

            // 点在「完成」上：收工
            if (_toolbar.Visibility == Visibility.Visible)
            {
                if (_doneRect.Contains(point))
                {
                    Finish();
                    return;
                }

                // 点在操作条空白处：什么也不做，别顺手起个新选区
                if (GetToolbarRect().Contains(point)) return;
            }

            // 双击空白处：选中整屏（不是直接截，仍然要点完成）
            if (e.ClickCount >= 2 && !(_hasSelection && _rect.Contains(point)))
            {
                _rect = new Rect(0, 0, _canvas.ActualWidth, _canvas.ActualHeight);
                _hasSelection = true;
                UpdateSelection();
                ShowToolbar();
                return;
            }

            if (_hasSelection)
            {
                var edge = HitEdge(point, _rect);
                if (edge != Edge.None)
                {
                    _mode = DragMode.Resize;
                    _edge = edge;
                    _baseRect = _rect;
                    _start = point;
                    CaptureMouse();
                    return;
                }

                if (_rect.Contains(point))
                {
                    _mode = DragMode.Move;
                    _baseRect = _rect;
                    _start = point;
                    CaptureMouse();
                    return;
                }
            }

            // 空白处按下：重新框一块
            _mode = DragMode.New;
            _start = point;
            _rect = new Rect(point, point);
            _hasSelection = true;
            _selection.Visibility = Visibility.Visible;
            HideToolbar();
            UpdateSelection();
            CaptureMouse();
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            var point = e.GetPosition(_canvas);

            if (_mode == DragMode.None)
            {
                UpdateHoverDone(point);
                UpdateCursor(point);
                return;
            }

            switch (_mode)
            {
                case DragMode.New:
                    _rect = Normalize(_start, point);
                    break;

                case DragMode.Move:
                {
                    var dx = point.X - _start.X;
                    var dy = point.Y - _start.Y;
                    var moved = new Rect(_baseRect.X + dx, _baseRect.Y + dy, _baseRect.Width, _baseRect.Height);

                    // 移动时不许跑出屏幕
                    if (moved.X < 0) moved.X = 0;
                    if (moved.Y < 0) moved.Y = 0;
                    if (moved.Right > _canvas.ActualWidth) moved.X = _canvas.ActualWidth - moved.Width;
                    if (moved.Bottom > _canvas.ActualHeight) moved.Y = _canvas.ActualHeight - moved.Height;
                    _rect = moved;
                    break;
                }

                case DragMode.Resize:
                {
                    var left = _baseRect.Left;
                    var top = _baseRect.Top;
                    var right = _baseRect.Right;
                    var bottom = _baseRect.Bottom;

                    if ((_edge & Edge.Left) != 0) left = Math.Min(point.X, right - 1);
                    if ((_edge & Edge.Right) != 0) right = Math.Max(point.X, left + 1);
                    if ((_edge & Edge.Top) != 0) top = Math.Min(point.Y, bottom - 1);
                    if ((_edge & Edge.Bottom) != 0) bottom = Math.Max(point.Y, top + 1);

                    _rect = new Rect(left, top, right - left, bottom - top);
                    break;
                }
            }

            UpdateSelection();
            HideToolbar();
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (_mode == DragMode.None) return;

            var mode = _mode;
            _mode = DragMode.None;
            ReleaseMouseCapture();

            // 只是点了一下空白：退回未选中状态
            if (mode == DragMode.New && (_rect.Width < 4 || _rect.Height < 4))
            {
                _hasSelection = false;
                _selection.Visibility = Visibility.Collapsed;
                ResetDim();
                HideToolbar();
                return;
            }

            _hasSelection = true;
            UpdateSelection();
            ShowToolbar();
            UpdateCursor(e.GetPosition(_canvas));
        }

        /// <summary>点「完成」时才按当前选区裁图并退出。</summary>
        private void Finish()
        {
            if (!_hasSelection || _rect.Width < 1 || _rect.Height < 1)
            {
                Result = null;
                Close();
                return;
            }

            // 实际缩放比按"截图像素 / 画布 DIP"算，比问 DPI 更稳（DPI 声明和窗口实际缩放可能不一致）
            var scale = GetPixelScale();
            int x = (int)Math.Round(_rect.X * scale.X);
            int y = (int)Math.Round(_rect.Y * scale.Y);
            int w = (int)Math.Round(_rect.Width * scale.X);
            int h = (int)Math.Round(_rect.Height * scale.Y);

            x = Math.Max(0, Math.Min(x, _shot.PixelWidth - 1));
            y = Math.Max(0, Math.Min(y, _shot.PixelHeight - 1));
            w = Math.Max(1, Math.Min(w, _shot.PixelWidth - x));
            h = Math.Max(1, Math.Min(h, _shot.PixelHeight - y));

            EasyTool.Core.Storage.Log.Info(
                $"截图选区: 画布 {_canvas.ActualWidth:0.#}x{_canvas.ActualHeight:0.#} · DIP {_rect.X:0.#},{_rect.Y:0.#} {_rect.Width:0.#}x{_rect.Height:0.#} · 缩放 {scale.X:0.###},{scale.Y:0.###} · 裁剪 {x},{y} {w}x{h}");

            try
            {
                var crop = new CroppedBitmap(_shot, new Int32Rect(x, y, w, h));
                crop.Freeze();
                Result = crop;
            }
            catch
            {
                Result = null;
            }

            Close();
        }

        private void UpdateSelection()
        {
            Canvas.SetLeft(_selection, _rect.X);
            Canvas.SetTop(_selection, _rect.Y);
            _selection.Width = Math.Max(0, _rect.Width);
            _selection.Height = Math.Max(0, _rect.Height);

            // 选区从压暗层里挖掉，底下就是原图本身（天然的"提亮"效果，没有坐标换算）
            var full = new RectangleGeometry(new Rect(0, 0, _canvas.ActualWidth, _canvas.ActualHeight));
            var hole = new RectangleGeometry(_rect);
            _dim.Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, hole);
        }

        private void ShowToolbar()
        {
            var scale = GetPixelScale();
            var w = (int)Math.Round(_rect.Width * scale.X);
            var h = (int)Math.Round(_rect.Height * scale.Y);
            _sizeText.Text = $"{w} × {h}";

            _toolbar.Visibility = Visibility.Visible;
            _toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var size = _toolbar.DesiredSize;

            // 默认贴在选区下方、右对齐；下面放不下就翻到上面
            var left = _rect.Right - size.Width;
            var top = _rect.Bottom + 8;
            if (top + size.Height > _canvas.ActualHeight - 8) top = _rect.Top - size.Height - 8;
            if (top < 8) top = 8;
            if (left + size.Width > _canvas.ActualWidth - 8) left = _canvas.ActualWidth - size.Width - 8;
            if (left < 8) left = 8;

            Canvas.SetLeft(_toolbar, left);
            Canvas.SetTop(_toolbar, top);

            // 「完成」在操作条右侧，留 10 的右内边距；命中区外扩 2 让手感松一点
            var button = _done.DesiredSize;
            var buttonLeft = left + size.Width - 10 - button.Width;
            var buttonTop = top + (size.Height - button.Height) / 2;
            _doneRect = new Rect(buttonLeft - 2, buttonTop - 2, button.Width + 4, button.Height + 4);
        }

        private Rect GetToolbarRect()
        {
            var size = _toolbar.DesiredSize;
            return new Rect(Canvas.GetLeft(_toolbar), Canvas.GetTop(_toolbar), size.Width, size.Height);
        }

        private void UpdateHoverDone(Point p)
        {
            var over = _toolbar.Visibility == Visibility.Visible && _doneRect.Contains(p);
            if (over == _hoverDone) return;

            _hoverDone = over;
            _done.Background = over ? _doneHoverBrush : _doneBrush;
        }

        private void HideToolbar()
        {
            _toolbar.Visibility = Visibility.Collapsed;
            if (!_hoverDone) return;
            _hoverDone = false;
            _done.Background = _doneBrush;
        }

        private void ResetDim()
        {
            _dim.Data = new RectangleGeometry(new Rect(0, 0, _canvas.ActualWidth, _canvas.ActualHeight));
        }

        /// <summary>判断点在选区的哪条边 / 哪个角上（带容差）。</summary>
        private static Edge HitEdge(Point p, Rect rect)
        {
            if (rect.Width < 1 || rect.Height < 1) return Edge.None;

            var nearLeft = Math.Abs(p.X - rect.Left) <= EdgeTolerance;
            var nearRight = Math.Abs(p.X - rect.Right) <= EdgeTolerance;
            var nearTop = Math.Abs(p.Y - rect.Top) <= EdgeTolerance;
            var nearBottom = Math.Abs(p.Y - rect.Bottom) <= EdgeTolerance;

            var inX = p.X >= rect.Left - EdgeTolerance && p.X <= rect.Right + EdgeTolerance;
            var inY = p.Y >= rect.Top - EdgeTolerance && p.Y <= rect.Bottom + EdgeTolerance;
            if (!inX || !inY) return Edge.None;

            var edge = Edge.None;
            if (nearLeft) edge |= Edge.Left;
            else if (nearRight) edge |= Edge.Right;
            if (nearTop) edge |= Edge.Top;
            else if (nearBottom) edge |= Edge.Bottom;
            return edge;
        }

        private void UpdateCursor(Point p)
        {
            if (_hoverDone)
            {
                Cursor = Cursors.Hand;
                return;
            }

            if (!_hasSelection)
            {
                Cursor = Cursors.Cross;
                return;
            }

            var edge = HitEdge(p, _rect);
            Cursor = edge switch
            {
                Edge.Left or Edge.Right => Cursors.SizeWE,
                Edge.Top or Edge.Bottom => Cursors.SizeNS,
                Edge.Left | Edge.Top => Cursors.SizeNWSE,
                Edge.Right | Edge.Bottom => Cursors.SizeNWSE,
                Edge.Right | Edge.Top => Cursors.SizeNESW,
                Edge.Left | Edge.Bottom => Cursors.SizeNESW,
                _ => _rect.Contains(p) ? Cursors.SizeAll : Cursors.Cross
            };
        }

        private (double X, double Y) GetPixelScale()
        {
            var width = _canvas.ActualWidth;
            var height = _canvas.ActualHeight;
            if (width < 1 || height < 1) return (1, 1);
            return (_shot.PixelWidth / width, _shot.PixelHeight / height);
        }

        private static Rect Normalize(Point a, Point b) => new(
            Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
            Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy, uint flags);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    }
}
