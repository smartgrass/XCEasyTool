using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using EasyTool.App.Services;
using EasyTool.Core.Apps;

namespace EasyTool.App.Views;

/// <summary>应用管理：开关主页上的应用（原型里的滑动开关）。</summary>
public partial class AppManagerView : UserControl
{
    private readonly IAppContext _context;

    public AppManagerView(IAppContext context)
    {
        InitializeComponent();
        _context = context;
        Build();
    }

    private void Build()
    {
        AppHost.Children.Clear();

        AppHost.Children.Add(new TextBlock
        {
            Text = "应用全部内置，不加载外部 dll；关掉的会从主页消失。开关即时生效。",
            FontSize = 10.5,
            LineHeight = 15.75,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 2, 4, 8),
            Foreground = Theme.Res("SubTextBrush")
        });

        foreach (var app in _context.Apps)
        {
            AppHost.Children.Add(BuildRow(app));
        }
    }

    private FrameworkElement BuildRow(IApp app)
    {
        var iconSource = AppIcons.Load(app.IconName);

        var miniContent = new FrameworkElement();
        if (iconSource != null)
        {
            miniContent = new Image
            {
                Source = iconSource,
                Width = 17,
                Height = 17,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        else
        {
            miniContent = new TextBlock
            {
                Text = app.Glyph,
                FontSize = 15,
                FontFamily = new FontFamily("Segoe UI Emoji"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        var mini = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(9),
            Background = new LinearGradientBrush(ParseColor(app.GradientFrom), ParseColor(app.GradientTo), 45),
            Child = miniContent
        };

        var name = new TextBlock
        {
            Text = app.Name,
            FontSize = 12.5,
            Foreground = (Brush)FindResource("TextBrush")
        };
        var desc = new TextBlock
        {
            Text = $"{app.Id} · {app.Desc}",
            FontSize = 10.5,
            Margin = new Thickness(0, 1, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = (Brush)FindResource("SubTextBrush")
        };

        var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        meta.Children.Add(name);
        meta.Children.Add(desc);

        var toggle = new ToggleButton
        {
            Style = (Style)FindResource("SwitchButton"),
            IsChecked = _context.Data.Settings.IsAppEnabled(app.Id),
            VerticalAlignment = VerticalAlignment.Center,
            Tag = app.Id
        };
        toggle.Checked += Toggle_Changed;
        toggle.Unchecked += Toggle_Changed;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        Grid.SetColumn(mini, 0);
        Grid.SetColumn(meta, 1);
        Grid.SetColumn(toggle, 2);
        meta.Margin = new Thickness(9, 0, 8, 0);
        grid.Children.Add(mini);
        grid.Children.Add(meta);
        grid.Children.Add(toggle);

        return new Border
        {
            Background = (Brush)FindResource("CardBg"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 9, 10, 9),
            Margin = new Thickness(0, 0, 0, 7),
            Child = grid
        };
    }

    private void Toggle_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string appId } box) return;

        var on = box.IsChecked == true;
        if (appId == Core.Models.AppIds.Apps && !on)
        {
            // 关掉就没有入口再打开了，所以不允许
            box.IsChecked = true;
            _context.Toast("应用管理不能关闭");
            return;
        }

        var app = FindApp(appId);
        _context.Data.Settings.SetAppEnabled(appId, on);
        _context.Data.Save();
        _context.InvalidateHome();
        _context.Toast($"{app?.Name ?? appId} 已{(on ? "开启" : "关闭")}");
    }

    private IApp? FindApp(string id)
    {
        foreach (var app in _context.Apps)
        {
            if (app.Id == id) return app;
        }
        return null;
    }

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
