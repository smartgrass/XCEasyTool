using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyTool.App.Services;
using EasyTool.App.Views;
using EasyTool.Core.Apps;
using EasyTool.Core.Models;
using EasyTool.Core.Storage;
using Wf = System.Windows.Forms;

namespace EasyTool.App;

public partial class MainWindow : Window, IAppContext
{
    private readonly DataStore _data;
    private readonly AppRegistry _registry;
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _saveTimer;

    private FrameworkElement? _currentView;
    private bool _closing;

    public MainWindow(DataStore data, AppRegistry registry)
    {
        _data = data;
        _registry = registry;

        InitializeComponent();

        Data = data;
        ApplyPlacement();
        LoadWallpaper();
        Topmost = _data.Settings.Topmost;

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1700) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            ToastHost.Visibility = Visibility.Collapsed;
        };

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            _data.Save();
        };

        AllowDrop = true;
        PreviewKeyDown += OnPreviewKeyDown;
        DragOver += OnWindowDragOver;
        Drop += OnWindowDrop;
        SizeChanged += (_, _) => CaptureGeometry();
        LocationChanged += (_, _) => CaptureGeometry();

        var overridePage = StartPageOverride;
        if (!string.IsNullOrEmpty(overridePage))
        {
            if (string.Equals(overridePage, "settings", StringComparison.OrdinalIgnoreCase)) ShowSettings();
            else if (_registry.Find(overridePage) is { } forced) NavigateTo(forced);
            else NavigateHome();
            return;
        }

        var startApp = ResolveStartApp();
        if (startApp != null) NavigateTo(startApp);
        else NavigateHome();
    }

    /// <summary>调试用：命令行 --page= 指定的首屏。</summary>
    public static string? StartPageOverride { get; set; }

    public event EventHandler? ExitRequested;

    public event EventHandler? HiddenToTray;

    // ================================================================ IAppContext

    public DataStore Data { get; }

    public IReadOnlyList<IApp> Apps => _registry.Apps;

    public ImageSource? WallpaperImage { get; private set; }

    public void Toast(string message)
    {
        ToastText.Text = message;
        ToastHost.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    public bool Confirm(string title, string message, string okText)
    {
        var result = false;
        var frame = new DispatcherFrame();
        var card = BuildDialog(title, message, okText, ok =>
        {
            result = ok;
            DialogHost.Children.Clear();
            DialogHost.Visibility = Visibility.Collapsed;
            frame.Continue = false;
        });

        DialogHost.Children.Clear();
        DialogHost.Children.Add(card);
        DialogHost.Visibility = Visibility.Visible;
        Dispatcher.PushFrame(frame);
        return result;
    }

    public string? Prompt(string title, string? initial)
    {
        string? result = null;
        var frame = new DispatcherFrame();
        var card = BuildPromptDialog(title, initial, value =>
        {
            result = value;
            DialogHost.Children.Clear();
            DialogHost.Visibility = Visibility.Collapsed;
            frame.Continue = false;
        });

        DialogHost.Children.Clear();
        DialogHost.Children.Add(card);
        DialogHost.Visibility = Visibility.Visible;
        Dispatcher.PushFrame(frame);
        return result;
    }

    public string? PromptMultiline(string title, string text)
    {
        string? result = null;
        var frame = new DispatcherFrame();
        var card = BuildTextEditorDialog(title, text, value =>
        {
            result = value;
            DialogHost.Children.Clear();
            DialogHost.Visibility = Visibility.Collapsed;
            frame.Continue = false;
        });

        DialogHost.Children.Clear();
        DialogHost.Children.Add(card);
        DialogHost.Visibility = Visibility.Visible;
        Dispatcher.PushFrame(frame);
        return result;
    }

    public void InvalidateHome()
    {
        if (_currentView is HomeView home) home.Reload();
    }

    public void ResetWindowSize()
    {
        Width = 340;
        Height = 600;
        CenterOnPrimary();
        CaptureGeometry();
        _data.Save();
    }

    // ================================================================ 页面路由

    private IApp? ResolveStartApp()
    {
        var settings = _data.Settings;
        IApp? app = settings.StartMode switch
        {
            StartMode.App => _registry.Find(settings.StartAppId),
            StartMode.Last => _registry.Find(settings.LastAppId),
            _ => null
        };

        if (app != null && !settings.IsAppEnabled(app.Id)) app = null;
        return app;
    }

    public void NavigateHome()
    {
        var home = new HomeView(this, _registry, NavigateTo, ShowSettings, WallpaperImage);
        ContentHost.Content = home;
        _currentView = home;
        TitleText.Text = "EasyTool";
        BackButton.Visibility = Visibility.Collapsed;
        _data.Settings.LastAppId = null;
        MarkDirty();
    }

    public void NavigateTo(IApp app)
    {
        try
        {
            var view = app.CreateView(this);
            ContentHost.Content = view;
            _currentView = view;
            TitleText.Text = app.Name;
            BackButton.Visibility = Visibility.Visible;
            _data.Settings.LastAppId = app.Id;
            MarkDirty();
        }
        catch (Exception ex)
        {
            Log.Error("打开应用失败：" + app.Id, ex);
            Toast("应用打开失败");
        }
    }

    private void ShowSettings()
    {
        var view = new SettingsView(this);
        ContentHost.Content = view;
        _currentView = view;
        TitleText.Text = "设置";
        BackButton.Visibility = Visibility.Visible;
        _data.Settings.LastAppId = null;
        MarkDirty();
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) => NavigateHome();

    // ================================================================ 窗口行为

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            return;
        }

        try { DragMove(); } catch { /* 鼠标提前抬起，忽略 */ }
    }

    private void MinButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        HiddenToTray?.Invoke(this, EventArgs.Empty);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyPlacement()
    {
        var win = _data.Settings.Win;

        Width = Math.Max(MinWidth, Math.Min(520, win.Width <= 0 ? 340 : win.Width));
        Height = Math.Max(MinHeight, Math.Min(900, win.Height <= 0 ? 600 : win.Height));

        if (win.Left is double left && win.Top is double top)
        {
            Left = left;
            Top = top;
            if (!IsOnAnyScreen()) CenterOnPrimary();
        }
        else
        {
            CenterOnPrimary();
        }
    }

    private void CenterOnPrimary()
    {
        var area = Wf.Screen.PrimaryScreen?.WorkingArea ?? new System.Drawing.Rectangle(0, 0, 1366, 768);
        Left = area.X + (area.Width - Width) / 2.0;
        Top = area.Y + (area.Height - Height) / 2.0;
    }

    private bool IsOnAnyScreen()
    {
        try
        {
            var rect = new System.Drawing.Rectangle((int)Left, (int)Top, (int)Width, (int)Height);
            return Wf.Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(rect));
        }
        catch
        {
            return true;
        }
    }

    private void CaptureGeometry()
    {
        if (WindowState != WindowState.Normal) return;
        var win = _data.Settings.Win;
        win.Width = Width;
        win.Height = Height;
        win.Left = Left;
        win.Top = Top;
    }

    public void PersistState()
    {
        CaptureGeometry();
        _data.Save();
    }

    public void CloseForExit()
    {
        _closing = true;
        try { Close(); } catch { /* 忽略 */ }
    }

    /// <summary>窗口是否已经真正关闭：已关闭时不能再 Show（单实例唤醒会撞上这个）。</summary>
    public bool IsClosed { get; private set; }

    protected override void OnClosed(EventArgs e)
    {
        IsClosed = true;
        base.OnClosed(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        PersistState();
        if (!_closing)
        {
            e.Cancel = true;
            ExitRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        base.OnClosing(e);
    }

    private void MarkDirty()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    // ================================================================ 壁纸

    private void LoadWallpaper()
    {
        var path = _data.PickWallpaper();
        WallpaperImage = path == null ? null : LoadBitmap(path, 700);
    }

    public void RefreshWallpaper()
    {
        LoadWallpaper();
        InvalidateHome();
        Toast(WallpaperImage == null ? "未找到可用壁纸" : "壁纸已更新");
    }

    /// <summary>从托盘/最小化回来时静默换一张壁纸（不弹 toast）。</summary>
    public void RefreshWallpaperSilently()
    {
        if (string.IsNullOrWhiteSpace(_data.Settings.WallpaperDir)) return;

        LoadWallpaper();
        InvalidateHome();
    }

    public void ClearWallpaper()
    {
        _data.Settings.WallpaperDir = string.Empty;
        try
        {
            foreach (var file in System.IO.Directory.EnumerateFiles(_data.Root, "wallpaper_cache.*"))
            {
                System.IO.File.Delete(file);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("删除壁纸缓存失败", ex);
        }

        WallpaperImage = null;
        _data.Save();
        InvalidateHome();
        Toast("壁纸已清除，使用内置底色");
    }

    public void UseDemoWallpaper()
    {
        try
        {
            var folder = System.IO.Path.Combine(_data.Root, "wallpaper_demo");
            System.IO.Directory.CreateDirectory(folder);
            var file = System.IO.Path.Combine(folder, "demo.png");

            var visual = new System.Windows.Media.DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var rect = new Rect(0, 0, 680, 1200);
                var gradient = new System.Windows.Media.LinearGradientBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#E8EFFF"),
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#F3F1FB"), 165);
                dc.DrawRectangle(gradient, null, rect);

                var blobs = new (double X, double Y, double R, string Color, double Alpha)[]
                {
                    (0.14, 0.10, 0.62, "#BBD3FF", 0.55),
                    (0.92, 0.30, 0.55, "#D9CCF8", 0.45),
                    (0.22, 0.74, 0.66, "#C7E6FF", 0.42),
                    (0.86, 0.94, 0.48, "#FFE3C7", 0.40)
                };

                foreach (var (x, y, r, color, alpha) in blobs)
                {
                    var color1 = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(color);
                    var brush = new System.Windows.Media.RadialGradientBrush(
                        System.Windows.Media.Color.FromArgb((byte)(alpha * 255), color1.R, color1.G, color1.B),
                        System.Windows.Media.Colors.Transparent)
                    {
                        GradientOrigin = new Point(0.5, 0.5),
                        Center = new Point(0.5, 0.5),
                        RadiusX = 0.5,
                        RadiusY = 0.5
                    };

                    var size = r * 1200;
                    dc.DrawEllipse(brush, null, new Point(x * 680, y * 1200), size / 2, size / 2);
                }
            }

            var target = new System.Windows.Media.Imaging.RenderTargetBitmap(680, 1200, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            target.Render(visual);

            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(target));
            using (var stream = System.IO.File.Create(file))
            {
                encoder.Save(stream);
            }

            _data.Settings.WallpaperDir = folder;
            _data.Save();
            RefreshWallpaper();
        }
        catch (Exception ex)
        {
            Toast("示例壁纸生成失败：" + ex.Message);
        }
    }

    public void OpenApp(string appId)
    {
        if (_registry.Find(appId) is not { } app)
        {
            Toast("没有这个应用");
            return;
        }
        NavigateTo(app);
    }

    private static BitmapSource? LoadBitmap(string path, int decodeWidth)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = decodeWidth;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Log.Warn("载入图片失败：" + path, ex);
            return null;
        }
    }

    // ================================================================ 剪切板采集

    /// <summary>只能手动触发：Ctrl+V，或列表空白处右键。剪贴板没有文字/图片时给提示。</summary>
    public void PasteFromClipboard()
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            try
            {
                if (System.Windows.Clipboard.ContainsText())
                {
                    var text = System.Windows.Clipboard.GetText();
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        Toast("剪贴板里没有文字或图片");
                        return;
                    }
                    AddTextEntry(text.Length > 200000 ? text[..200000] : text, "clipboard");
                    return;
                }

                if (System.Windows.Clipboard.ContainsImage())
                {
                    var image = System.Windows.Clipboard.GetImage();
                    if (image != null)
                    {
                        AddImageEntry(FitWidth(image, 1600), EntryKind.Image, "clipboard");
                        return;
                    }
                }

                Toast("剪贴板里没有文字或图片");
                return;
            }
            catch (Exception ex)
            {
                Log.Warn("读取剪贴板失败", ex);
                System.Threading.Thread.Sleep(40);
            }
        }

        Toast("剪贴板被占用，请稍后再试");
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // 弹层里（编辑框、输入框）让 Ctrl+V 走正常粘贴
        if (DialogHost.Visibility == Visibility.Visible) return;
        if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control) return;
        if (_currentView is not ClipboardView) return;

        PasteFromClipboard();
        e.Handled = true;
    }

    private void AddTextEntry(string text, string source)
    {
        var entry = new Entry
        {
            GroupId = ClipboardState.Instance.GroupId,
            Kind = EntryKind.Text,
            Text = text,
            Source = source
        };
        _data.AddEntry(entry);
        MarkDirty();
        if (_currentView is ClipboardView view) view.Reload();
        Toast($"已收进「{_data.GetGroup(entry.GroupId).Name}」");
    }

    /// <summary>超过 maxWidth 的图按比例缩小（剪贴板里的截图常常是 4K）。</summary>
    private static BitmapSource FitWidth(BitmapSource source, int maxWidth)
    {
        if (source.PixelWidth <= maxWidth) return source;

        var scale = (double)maxWidth / source.PixelWidth;
        var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        scaled.Freeze();
        return scaled;
    }

    private void AddImageEntry(BitmapSource image, EntryKind kind, string source)
    {
        var relative = _data.SaveImage(image);
        var entry = new Entry
        {
            GroupId = ClipboardState.Instance.GroupId,
            Kind = kind,
            FilePath = relative,
            Source = source
        };
        _data.AddEntry(entry);
        MarkDirty();
        if (_currentView is ClipboardView view) view.Reload();
        Toast($"已收进「{_data.GetGroup(entry.GroupId).Name}」");
    }

    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasDroppableData(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private static bool HasDroppableData(IDataObject data) =>
        data.GetDataPresent(System.Windows.DataFormats.FileDrop) ||
        data.GetDataPresent(System.Windows.DataFormats.Bitmap);

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        if (!HasDroppableData(e.Data)) return;

        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] files)
        {
            var added = 0;
            foreach (var file in files)
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".bmp" && ext != ".gif" && ext != ".webp")
                    continue;

                var bitmap = LoadBitmap(file, 1600);
                if (bitmap == null) continue;
                AddImageEntry(bitmap, EntryKind.Image, "drag");
                added++;
            }

            if (added == 0) Toast("只支持图片文件");
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(System.Windows.DataFormats.Bitmap) is BitmapSource source)
        {
            AddImageEntry(source, EntryKind.Image, "drag");
            e.Handled = true;
        }
    }

    // ================================================================ 确认弹层

    private UIElement BuildPromptDialog(string title, string? initial, Action<string?> done)
    {
        var card = new Border
        {
            Width = 244,
            Background = (Brush)FindResource("DialogBg"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 12),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 2,
                Opacity = 0.18,
                Color = Colors.Black
            }
        };

        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush"),
            Margin = new Thickness(0, 0, 0, 9)
        });

        var box = new TextBox
        {
            Text = initial ?? string.Empty,
            Style = (Style)FindResource("EditBox")
        };
        stack.Children.Add(box);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };

        var cancel = new Button
        {
            Content = "取消",
            Style = (Style)FindResource("GhostButton"),
            MinWidth = 58
        };
        cancel.Click += (_, _) => done(null);

        var ok = new Button
        {
            Content = "确定",
            Style = (Style)FindResource("PrimaryButton"),
            MinWidth = 62,
            Height = 27,
            Margin = new Thickness(8, 0, 0, 0)
        };
        ok.Click += (_, _) => done(box.Text);

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) done(box.Text);
            else if (e.Key == Key.Escape) done(null);
        };

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        card.Child = stack;

        var host = new Grid();
        host.Children.Add(card);
        host.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        return host;
    }

    private UIElement BuildTextEditorDialog(string title, string text, Action<string?> done)
    {
        var card = new Border
        {
            Width = 268,
            Background = (Brush)FindResource("DialogBg"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 12),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 2,
                Opacity = 0.18,
                Color = Colors.Black
            }
        };

        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush"),
            Margin = new Thickness(0, 0, 0, 9)
        });

        var box = new TextBox
        {
            Text = text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalContentAlignment = VerticalAlignment.Top,
            FontSize = 12,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = (Brush)FindResource("TextBrush"),
            CaretBrush = (Brush)FindResource("TextBrush"),
            SelectionBrush = (Brush)FindResource("PrimaryBrush"),
            Padding = new Thickness(0),
            Height = 128
        };

        var boxFrame = new Border
        {
            BorderBrush = (Brush)FindResource("InputBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Background = (Brush)FindResource("InputBg"),
            Padding = new Thickness(8, 4, 4, 4),
            Child = box
        };
        stack.Children.Add(boxFrame);

        var warn = new TextBlock
        {
            Text = "内容不能为空",
            FontSize = 10.5,
            Foreground = (Brush)FindResource("DangerBrush"),
            Margin = new Thickness(0, 6, 0, 0),
            Visibility = Visibility.Collapsed
        };
        stack.Children.Add(warn);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };

        var cancel = new Button
        {
            Content = "取消",
            Style = (Style)FindResource("GhostButton"),
            MinWidth = 58
        };
        cancel.Click += (_, _) => done(null);

        void Save()
        {
            if (string.IsNullOrWhiteSpace(box.Text))
            {
                warn.Visibility = Visibility.Visible;
                box.Focus();
                return;
            }
            done(box.Text);
        }

        var ok = new Button
        {
            Content = "保存",
            Style = (Style)FindResource("PrimaryButton"),
            MinWidth = 62,
            Height = 27,
            Margin = new Thickness(8, 0, 0, 0)
        };
        ok.Click += (_, _) => Save();

        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                done(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                Save();
                e.Handled = true;
            }
            else if (warn.Visibility == Visibility.Visible)
            {
                warn.Visibility = Visibility.Collapsed;
            }
        };

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        card.Child = stack;

        var host = new Grid();
        host.Children.Add(card);
        host.Loaded += (_, _) =>
        {
            box.Focus();
            box.CaretIndex = box.Text.Length;
        };
        return host;
    }

    private UIElement BuildDialog(string title, string message, string okText, Action<bool> done)
    {
        var isDanger = okText.Contains("清空") || okText.Contains("删除");

        var card = new Border
        {
            Width = 244,
            Background = (Brush)FindResource("DialogBg"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 14, 16, 12),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 18,
                ShadowDepth = 2,
                Opacity = 0.18,
                Color = Colors.Black
            }
        };

        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextBrush"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        stack.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 11.5,
            LineHeight = 18,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("SubTextBrush")
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0)
        };

        var cancel = new Button
        {
            Content = "取消",
            Style = (Style)FindResource("GhostButton"),
            MinWidth = 58
        };
        cancel.Click += (_, _) => done(false);

        var ok = new Button
        {
            Content = okText,
            Style = (Style)FindResource("PrimaryButton"),
            MinWidth = 62,
            Height = 27,
            Margin = new Thickness(8, 0, 0, 0),
            Background = isDanger ? (Brush)FindResource("DangerBrush") : (Brush)FindResource("PrimaryBrush")
        };
        ok.Click += (_, _) => done(true);

        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        stack.Children.Add(buttons);
        card.Child = stack;

        var host = new Grid();
        host.Children.Add(card);
        return host;
    }
}
