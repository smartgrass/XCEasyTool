using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using EasyTool.App.Services;
using EasyTool.Core.Apps;

namespace EasyTool.App.Views;

/// <summary>手机桌面式主页：4 列方格图标，超出分页。</summary>
public partial class HomeView : UserControl
{
    private const int Columns = 4;
    private const int Rows = 3;
    private const int PerPage = Columns * Rows;

    private readonly IAppContext _context;
    private readonly AppRegistry _registry;
    private readonly Action<IApp> _open;
    private readonly Action _openSettings;

    private List<IApp> _apps = new();
    private int _page;

    public HomeView(IAppContext context, AppRegistry registry, Action<IApp> open, Action openSettings,
        ImageSource? wallpaper)
    {
        InitializeComponent();

        _context = context;
        _registry = registry;
        _open = open;
        _openSettings = openSettings;

        if (wallpaper != null)
        {
            var brush = new ImageBrush(wallpaper) { Stretch = Stretch.UniformToFill };
            brush.Freeze();
            WallpaperLayer.Background = brush;
            VeilLayer.Opacity = Math.Clamp(context.Data.Settings.VeilOpacity, 0, 1);
        }
        else
        {
            // 没有壁纸时白蒙版不生效，用当前主题的渐变底
            WallpaperLayer.Background = Theme.HomeBackdrop();
            VeilLayer.Visibility = Visibility.Collapsed;
        }

        Reload();
    }

    public void Reload()
    {
        _apps = _registry.Apps
            .Where(a => _context.Data.Settings.IsAppEnabled(a.Id))
            .ToList();

        var pageCount = PageCount;
        if (_page >= pageCount) _page = Math.Max(0, pageCount - 1);

        RenderPage();
    }

    private int PageCount => Math.Max(1, (int)Math.Ceiling(_apps.Count / (double)PerPage));

    private void RenderPage()
    {
        var grid = new Grid { Margin = new Thickness(16, 16, 16, 0) };
        for (int c = 0; c < Columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        for (int r = 0; r < Rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var slice = _apps.Skip(_page * PerPage).Take(PerPage).ToList();
        for (int i = 0; i < slice.Count; i++)
        {
            var tile = BuildTile(slice[i]);
            if (tile is FrameworkElement element) element.Margin = new Thickness(6, 8, 6, 8);
            Grid.SetColumn(tile, i % Columns);
            Grid.SetRow(tile, i / Columns);
            grid.Children.Add(tile);
        }

        TileHost.Content = grid;
        RenderDots();

        PageHint.Text = PageCount <= 1
            ? $"每页 {Columns} × {Rows} = {PerPage} 个，超出自动分页"
            : $"每页 {PerPage} 个 · 第 {_page + 1} / {PageCount} 页 · 滚轮切换";
    }

    /// <summary>图标：优先用 Assets\icons 里的 emoji 图（与原型一致），取不到再退化成文字。</summary>
    private static FrameworkElement BuildIcon(IApp app)
    {
        var source = AppIcons.Load(app.IconName);
        if (source != null)
        {
            return new Image
            {
                Source = source,
                Width = 32,
                Height = 32,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        return new TextBlock
        {
            Text = app.Glyph,
            FontSize = 25,
            FontFamily = new FontFamily("Segoe UI Emoji"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private UIElement BuildTile(IApp app)
    {
        var icon = new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = new CornerRadius(16),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = new LinearGradientBrush(ParseColor(app.GradientFrom), ParseColor(app.GradientTo), 45),
            Effect = new DropShadowEffect
            {
                BlurRadius = 10,
                ShadowDepth = 4,
                Direction = 270,
                Opacity = 0.13,
                Color = Color.FromRgb(23, 28, 38)
            },
            Child = BuildIcon(app)
        };

        var label = new TextBlock
        {
            Text = app.Name,
            FontSize = 11,
            LineHeight = 13.75,
            MaxWidth = 66,
            MaxHeight = 28,
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Theme.Res("TextBrush")
        };

        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        panel.Children.Add(icon);
        panel.Children.Add(label);

        var button = new Button
        {
            Style = (Style)FindResource("TileButton"),
            Content = panel,
            ToolTip = app.Name
        };
        button.Click += (_, _) => _open(app);
        return button;
    }

    private void RenderDots()
    {
        DotHost.Children.Clear();
        var count = PageCount;
        if (count <= 1) return;

        for (int i = 0; i < count; i++)
        {
            bool on = i == _page;
            FrameworkElement dot = on
                ? new Border
                {
                    Width = 14,
                    Height = 6,
                    CornerRadius = new CornerRadius(3),
                    Background = Theme.Res("TextBrush")
                }
                : new System.Windows.Shapes.Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = Theme.Res("InputBorderBrush")
                };

            dot.Margin = new Thickness(3, 0, 3, 0);
            dot.Cursor = Cursors.Hand;
            int index = i;
            dot.MouseLeftButtonUp += (_, _) =>
            {
                _page = index;
                RenderPage();
            };
            DotHost.Children.Add(dot);
        }
    }

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (PageCount <= 1) return;
        var next = e.Delta < 0 ? _page + 1 : _page - 1;
        if (next < 0 || next >= PageCount) return;
        _page = next;
        RenderPage();
        e.Handled = true;
    }

    private void MenuBubble_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (MenuBubble.ContextMenu is ContextMenu menu)
        {
            menu.PlacementTarget = MenuBubble;
            menu.Placement = PlacementMode.Top;
            menu.IsOpen = true;
        }
        e.Handled = true;
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => _openSettings();

    private static Color ParseColor(string hex)
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return Colors.Gray;
        }
    }
}

