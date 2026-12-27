using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using EasyTool.App.Services;

namespace EasyTool.App.Views;

/// <summary>尚未实现的应用页占位。</summary>
public sealed class PlaceholderView : UserControl
{
    public PlaceholderView(string title, string note)
    {
        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(24, 0, 24, 30)
        };

        var constructionIcon = AppIcons.Load("construction");
        if (constructionIcon != null)
        {
            stack.Children.Add(new Image
            {
                Source = constructionIcon,
                Width = 30,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            });
        }

        stack.Children.Add(new TextBlock
        {
            Text = title + " · 即将开放",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            Foreground = Brush("TextBrush"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        stack.Children.Add(new TextBlock
        {
            Text = note,
            FontSize = 11.5,
            LineHeight = 19,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush("SubTextBrush")
        });

        Content = stack;
    }

    private static Brush Brush(string key) =>
        Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
}
