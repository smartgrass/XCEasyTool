using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace EasyTool.App.Services;

/// <summary>内置应用图标：`Assets\icons\{name}.png`（与 v8 原型同一套 Segoe Fluent emoji 图，已抠成透明底）。</summary>
public static class AppIcons
{
    private static readonly Dictionary<string, BitmapSource> Cache = new();

    public static BitmapSource? Load(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (Cache.TryGetValue(name, out var cached)) return cached;

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.UriSource = new Uri($"pack://application:,,,/Assets/icons/{name}.png", UriKind.Absolute);
            image.EndInit();
            image.Freeze();

            Cache[name] = image;
            return image;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 构造按钮里的「彩色图标 + 文字」复合内容。文字块存在 <see cref="FrameworkElement.Tag"/> 上，
    /// 后续可用 <see cref="SetLabelText"/> 只改文字、不动图标。
    /// </summary>
    public static StackPanel ButtonContent(string? iconName, string text, double iconSize = 13)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var source = Load(iconName);
        if (source != null)
        {
            panel.Children.Add(new Image
            {
                Source = source,
                Width = iconSize,
                Height = iconSize,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 5, 0)
            });
        }

        var label = new TextBlock
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.Children.Add(label);
        panel.Tag = label;
        return panel;
    }

    /// <summary>改复合内容里的文字（图标保留）；非复合内容时不处理。</summary>
    public static void SetLabelText(object? content, string text)
    {
        if ((content as StackPanel)?.Tag is TextBlock label)
            label.Text = text;
    }
}
