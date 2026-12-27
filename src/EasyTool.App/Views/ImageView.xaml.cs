using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EasyTool.App.Services;
using EasyTool.Core.Apps;
using EasyTool.Core.Models;

namespace EasyTool.App.Views;

/// <summary>图片：剪切板里所有图片 + 截图，2 列 4:3 预览，点开看大图。</summary>
public partial class ImageView : UserControl
{
    private readonly IAppContext _context;
    private List<Entry> _items = new();
    private double _lastWidth = -1;

    public ImageView(IAppContext context)
    {
        InitializeComponent();
        _context = context;

        SizeChanged += (_, e) =>
        {
            if (Math.Abs(e.NewSize.Width - _lastWidth) < 1) return;
            _lastWidth = e.NewSize.Width;
            Render();
        };

        Loaded += (_, _) => Render();
    }

    private void Render()
    {
        Grid2.Children.Clear();
        _items = _context.Data.Entries.Where(e => e.IsImage).ToList();

        EmptyText.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_items.Count == 0) return;

        double available = Math.Max(120, (ActualWidth > 0 ? ActualWidth : 324) - 16);
        double cellWidth = Math.Floor((available - 7) / 2);
        double cellHeight = Math.Floor(cellWidth * 3 / 4);
        double dpiScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int decode = (int)Math.Max(64, cellWidth * dpiScale);

        foreach (var entry in _items)
        {
            var path = _context.Data.AbsolutePath(entry);
            ImageSource? source = path == null ? null : Load(path, decode);

            var image = new Image
            {
                Source = source,
                Stretch = Stretch.UniformToFill,
                SnapsToDevicePixels = true
            };

            if (source != null)
            {
                image.Clip = new RectangleGeometry(new Rect(0, 0, cellWidth, cellHeight), 8, 8);
            }

            var cell = new Border
            {
                Width = cellWidth,
                Height = cellHeight,
                CornerRadius = new CornerRadius(8),
                Background = Theme.Res("LineBrush"),
                Margin = new Thickness(0, 0, 7, 7),
                Cursor = Cursors.Hand,
                Child = image,
                ToolTip = entry.SourceText + " · " + entry.CreatedAt.LocalDateTime.ToString("MM-dd HH:mm")
            };

            if (source == null)
            {
                cell.Child = new TextBlock
                {
                    Text = "图片已丢失",
                    FontSize = 10.5,
                    Foreground = (Brush)FindResource("SubTextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }

            var captured = entry;
            cell.MouseLeftButtonUp += (_, _) => Preview(captured);
            Grid2.Children.Add(cell);
        }
    }

    private void Preview(Entry entry)
    {
        var path = _context.Data.AbsolutePath(entry);
        var full = path == null ? null : Load(path, 0);
        if (full == null)
        {
            _context.Toast("图片文件找不到了");
            return;
        }

        var host = new Grid();
        host.Children.Add(new Image { Source = full, Stretch = Stretch.Uniform, Margin = new Thickness(12) });

        var tip = new TextBlock
        {
            Text = "Ctrl+C 复制 · Esc 关闭",
            Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)),
            Background = new SolidColorBrush(Color.FromArgb(0xA6, 0x1F, 0x23, 0x29)),
            FontSize = 11,
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 14, 14),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false
        };
        host.Children.Add(tip);

        var window = new Window
        {
            Title = "查看图片",
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanResizeWithGrip,
            Background = new SolidColorBrush(Color.FromRgb(0x0F, 0x13, 0x1A)),
            Topmost = true,
            Width = Math.Min(960, full.PixelWidth / 1.5 + 24),
            Height = Math.Min(760, full.PixelHeight / 1.5 + 24),
            Owner = _context as Window,
            Content = host
        };

        window.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                window.Close();
            }
            else if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control)
            {
                var ok = ClipboardHelper.TrySetImage(full);
                _context.Toast(ok ? "图片已复制" : "复制失败，请重试");
            }
        };
        window.MouseLeftButtonUp += (_, _) => window.Close();
        window.Show();
    }

    private static BitmapSource? Load(string path, int decodeWidth)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}
