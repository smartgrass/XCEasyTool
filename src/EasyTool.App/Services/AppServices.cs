using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace EasyTool.App.Services;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility.Visible;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is not Visibility.Visible;
}

/// <summary>剪切板「当前分组」的共享状态。</summary>
public sealed class ClipboardState
{
    private static readonly ClipboardState Shared = new();

    public static ClipboardState Instance => Shared;

    public string GroupId { get; private set; } = Core.Models.EntryGroup.DefaultId;

    public event Action? GroupChanged;

    public void SetGroup(string id)
    {
        if (GroupId == id) return;
        GroupId = id;
        GroupChanged?.Invoke();
    }
}

/// <summary>剪切板读写（带失败重试）。</summary>
public static class ClipboardHelper
{
    public static bool TrySetText(string text)
    {
        for (int i = 0; i < 4; i++)
        {
            try
            {
                Clipboard.SetDataObject(text, true);
                return true;
            }
            catch (Exception)
            {
                System.Threading.Thread.Sleep(30);
            }
        }
        return false;
    }

    public static bool TrySetImage(System.Windows.Media.Imaging.BitmapSource image)
    {
        for (int i = 0; i < 4; i++)
        {
            try
            {
                Clipboard.SetImage(image);
                return true;
            }
            catch (Exception)
            {
                System.Threading.Thread.Sleep(30);
            }
        }
        return false;
    }
}
