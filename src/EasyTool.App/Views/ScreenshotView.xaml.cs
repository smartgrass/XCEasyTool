using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyTool.App.Services;
using EasyTool.Core.Apps;
using EasyTool.Core.Models;
using EasyTool.Core.Storage;

namespace EasyTool.App.Views;

/// <summary>
/// 截图页：上半是截图入口，下半是「最近截图」临时预览。
/// 临时预览默认只留当天最近 3 条；自然日到点才清，但每张至少留 3 小时。
/// </summary>
public partial class ScreenshotView : UserControl
{
    private readonly IAppContext _context;

    private List<ShotRow> _rows = new();
    private ShotRow? _current;
    private bool _sheetLoading;

    public ScreenshotView(IAppContext context)
    {
        InitializeComponent();
        _context = context;
        Loaded += (_, _) => Reload();
    }

    private sealed class ShotRow
    {
        public ShotCacheItem Item { get; init; } = null!;
        public BitmapSource? Thumb { get; init; }
        public string SizeText { get; init; } = string.Empty;
        public string TimeText { get; init; } = string.Empty;
    }

    // ---------------------------------------------------------------- 列表

    public void Reload()
    {
        if (_context is null) return;

        var settings = _context.Data.Settings;
        var removed = _context.Data.PruneShotCache(DateTimeOffset.Now,
            settings.ShotCacheCapacity, settings.ShotCacheDays);
        if (removed > 0) _context.Data.Save();

        _rows = _context.Data.ShotCacheList().Select(MakeRow).ToList();
        ShotList.ItemsSource = _rows;

        var empty = _rows.Count == 0;
        EmptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = $"今天（{DateTime.Now:MM-dd}）还没有截图\n点上方「开始截图」框选一块，完成后再回来看";

        CountTag.Text = $"{_rows.Count} / {Capacity(settings)} 条 · {LifeShort(settings.ShotCacheDays)}";

        var life = settings.ShotCacheDays <= 1 ? "当天有效" : $"保留 {settings.ShotCacheDays} 天";
        NoteText.Text = $"临时截图最多 {Capacity(settings)} 条，{life}，每张至少留 3 小时；超出删最旧" +
                        (settings.ShotCacheArchive ? "，原图另存到 data\\images" : "，不另存原图") + "。";

        FootText.Text = settings.ShotCacheArchive ? "原图存在 data\\images" : "只留临时预览";
    }

    private ShotRow MakeRow(ShotCacheItem item)
    {
        var row = new ShotRow
        {
            Item = item,
            SizeText = $"{item.Width} × {item.Height}",
            TimeText = TimeLabel(item.CreatedAt),
            Thumb = LoadBitmap(_context.Data.AbsoluteShotPath(item), 172)
        };
        return row;
    }

    private static int Capacity(AppSettings settings) => Math.Clamp(settings.ShotCacheCapacity, 1, 10);

    private static string LifeShort(int days) => days <= 1 ? "当天有效" : $"保留 {days} 天";

    private static string LifeDescText(int days) => days <= 1
        ? "过了今天就清空；不足 3 小时的截图会留到满 3 小时再清"
        : $"按自然日算，保留今天和前面 {days - 1} 天，共 {days} 天；不足 3 小时的同样留到满 3 小时";

    private static string TimeLabel(DateTimeOffset ts)
    {
        var gap = (DateTime.Today - ts.LocalDateTime.Date).Days;
        var prefix = gap <= 0 ? "今天" : gap == 1 ? "昨天" : $"{gap} 天前";
        return prefix + " " + ts.LocalDateTime.ToString("HH:mm:ss");
    }

    private static BitmapSource? LoadBitmap(string? fullPath, int decodeWidth = 0)
    {
        if (fullPath is null) return null;

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.UriSource = new Uri(fullPath, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            Log.Warn("读取截图缩略图失败", ex);
            return null;
        }
    }

    // ---------------------------------------------------------------- 截图

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        var window = _context as Window;
        window?.Hide();

        // 等主窗口真的从屏幕上消失再截
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                Capture();
            }
            finally
            {
                window?.Show();
                window?.Activate();
            }
        };
        timer.Start();
    }

    private void Capture()
    {
        var image = RegionCapture.Capture();
        if (image == null)
        {
            _context.Toast("已取消截图");
            Reload();
            return;
        }

        var settings = _context.Data.Settings;
        var relativePath = _context.Data.SaveImage(image);

        var item = new ShotCacheItem
        {
            FilePath = relativePath,
            Width = image.PixelWidth,
            Height = image.PixelHeight,
            CreatedAt = DateTimeOffset.Now
        };

        // 默认同时写一条「图片」页的长期存档；关掉存档时只留临时预览
        if (settings.ShotCacheArchive) ArchiveEntry(item);

        _context.Data.AddShot(item);
        var removed = _context.Data.PruneShotCache(DateTimeOffset.Now,
            settings.ShotCacheCapacity, settings.ShotCacheDays);
        _context.Data.Save();

        var copied = settings.ShotCacheAutoCopy && ClipboardHelper.TrySetImage(image);

        Reload();

        var message = $"已截图 {image.PixelWidth}×{image.PixelHeight}";
        if (copied) message += " · 已复制到剪贴板";
        if (settings.ShotCacheArchive) message += " · 原图已存档";
        if (removed > 0) message += $" · 清理了 {removed} 条旧记录";
        _context.Toast(message);
    }

    /// <summary>给这条临时截图补一条「图片」页的存档，并标记为已存档。</summary>
    private void ArchiveEntry(ShotCacheItem item)
    {
        var entry = new Entry
        {
            Kind = EntryKind.Screenshot,
            Source = "screenshot",
            GroupId = EntryGroup.ScreenshotId,
            FilePath = item.FilePath,
            CreatedAt = item.CreatedAt
        };
        _context.Data.AddEntry(entry);
        item.Archived = true;
    }

    // ---------------------------------------------------------------- 行操作

    private void ShotRow_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ShotRow row }) OpenPreview(row);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ShotRow row } more) return;
        e.Handled = true;

        var menu = new ContextMenu
        {
            PlacementTarget = more,
            Placement = PlacementMode.Bottom
        };
        menu.Opened += (_, _) =>
        {
            var overflow = menu.ActualWidth - more.ActualWidth;
            if (overflow > 0) menu.HorizontalOffset -= overflow;
        };

        var copy = new MenuItem { Header = "复制到剪贴板" };
        copy.Click += (_, _) => CopyShot(row.Item);
        menu.Items.Add(copy);

        var archive = new MenuItem { Header = "加入长期存档" };
        archive.Click += (_, _) => ArchiveShot(row.Item);
        menu.Items.Add(archive);

        var remove = new MenuItem
        {
            Header = "从预览删除",
            Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush")
        };
        remove.Click += (_, _) => DeleteShot(row.Item);
        menu.Items.Add(remove);

        menu.IsOpen = true;
    }

    private void CopyShot(ShotCacheItem item)
    {
        var full = _context.Data.AbsoluteShotPath(item);
        if (full is null)
        {
            _context.Toast("图片文件已经不在了");
            return;
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(full, UriKind.Absolute);
            image.EndInit();
            image.Freeze();

            _context.Toast(ClipboardHelper.TrySetImage(image)
                ? "已复制到剪贴板"
                : "剪贴板被占用，稍后再试");
        }
        catch (Exception ex)
        {
            Log.Warn("复制截图失败", ex);
            _context.Toast("复制失败");
        }
    }

    private void ArchiveShot(ShotCacheItem item)
    {
        if (item.Archived)
        {
            _context.Toast("这条已经是长期存档");
            return;
        }

        ArchiveEntry(item);
        _context.Data.Save();
        Reload();
        _context.Toast("已加入长期存档");
    }

    private void DeleteShot(ShotCacheItem item)
    {
        var archived = item.Archived;

        _context.Data.RemoveShot(item);
        _context.Data.Save();

        if (_current?.Item == item) ClosePreview();
        Reload();

        _context.Toast(archived ? "已从临时预览删除（原图存档还在）" : "已从临时预览删除");
    }

    // ---------------------------------------------------------------- 大图预览

    private void OpenPreview(ShotRow row)
    {
        _current = row;

        var full = _context.Data.AbsoluteShotPath(row.Item);
        PreviewImage.Source = LoadBitmap(full, 640) ?? row.Thumb;
        PreviewSize.Text = row.SizeText;
        PreviewTime.Text = row.TimeText;
        PreviewTag.Text = "临时 · " + LifeShort(_context.Data.Settings.ShotCacheDays);

        PreviewLayer.Visibility = Visibility.Visible;
    }

    private void ClosePreview()
    {
        PreviewLayer.Visibility = Visibility.Collapsed;
        PreviewImage.Source = null;
        _current = null;
    }

    private void ClosePreview_Click(object sender, RoutedEventArgs e) => ClosePreview();

    private void ClosePreviewLink_Click(object sender, MouseButtonEventArgs e) => ClosePreview();

    private void PreviewMask_Click(object sender, MouseButtonEventArgs e) => ClosePreview();

    private void PreviewCopy_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        CopyShot(_current.Item);
    }

    private void PreviewArchive_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        ArchiveShot(_current.Item);
        PreviewTag.Text = "临时 · " + LifeShort(_context.Data.Settings.ShotCacheDays);
    }

    private void PreviewDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_current is null) return;
        DeleteShot(_current.Item);
    }

    // ---------------------------------------------------------------- 截图设置

    private void OpenSettings_Click(object sender, MouseButtonEventArgs e) => OpenSettings();

    private void OpenSettings()
    {
        var settings = _context.Data.Settings;

        _sheetLoading = true;
        CapSlider.Value = Capacity(settings);
        CapValueText.Text = Capacity(settings) + " 条";
        ArchiveSwitch.IsChecked = settings.ShotCacheArchive;
        CopySwitch.IsChecked = settings.ShotCacheAutoCopy;
        ApplyLifeButtons(settings.ShotCacheDays);
        LifeDesc.Text = LifeDescText(settings.ShotCacheDays);
        _sheetLoading = false;

        SettingsLayer.Visibility = Visibility.Visible;
    }

    private void CloseSettings_Click(object sender, RoutedEventArgs e) =>
        SettingsLayer.Visibility = Visibility.Collapsed;

    private void CloseSettingsLink_Click(object sender, MouseButtonEventArgs e) =>
        SettingsLayer.Visibility = Visibility.Collapsed;

    private void SheetMask_Click(object sender, MouseButtonEventArgs e) =>
        SettingsLayer.Visibility = Visibility.Collapsed;

    private void CapSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_sheetLoading || _context is null || !IsLoaded) return;

        var cap = (int)Math.Round(e.NewValue);
        var settings = _context.Data.Settings;
        CapValueText.Text = cap + " 条";

        if (settings.ShotCacheCapacity == cap) return;

        settings.ShotCacheCapacity = cap;
        var removed = _context.Data.PruneShotCache(DateTimeOffset.Now, cap, settings.ShotCacheDays);
        _context.Data.Save();
        Reload();

        if (removed > 0) _context.Toast($"按新设置只留最近 {cap} 条");
    }

    private void Life_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var days)) return;

        var settings = _context.Data.Settings;
        settings.ShotCacheDays = days;

        var removed = _context.Data.PruneShotCache(DateTimeOffset.Now, settings.ShotCacheCapacity, days);
        _context.Data.Save();

        _sheetLoading = true;
        ApplyLifeButtons(days);
        LifeDesc.Text = LifeDescText(days);
        _sheetLoading = false;

        Reload();

        if (removed > 0) _context.Toast($"按新存活时间清掉了 {removed} 条过期截图");
    }

    private void ApplyLifeButtons(int days)
    {
        foreach (var (button, value) in new[] { (LifeDay1, 1), (LifeDay3, 3), (LifeDay7, 7), (LifeDay30, 30) })
        {
            var on = value == days;
            button.SetResourceReference(Control.BackgroundProperty, on ? "PrimaryWeakBrush" : "CardBg");
            button.SetResourceReference(Control.BorderBrushProperty, on ? "PrimaryBrush" : "InputBorderBrush");
            button.SetResourceReference(Control.ForegroundProperty, on ? "PrimaryBrush" : "SubTextBrush");
            button.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void ArchiveSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_sheetLoading) return;

        var settings = _context.Data.Settings;
        settings.ShotCacheArchive = ArchiveSwitch.IsChecked == true;
        _context.Data.Save();
        Reload();

        _context.Toast(settings.ShotCacheArchive
            ? "截图原图会一并存档保留"
            : "截图只留临时预览，不另存原图");
    }

    private void CopySwitch_Click(object sender, RoutedEventArgs e)
    {
        if (_sheetLoading) return;

        var settings = _context.Data.Settings;
        settings.ShotCacheAutoCopy = CopySwitch.IsChecked == true;
        _context.Data.Save();
        Reload();

        _context.Toast(settings.ShotCacheAutoCopy ? "截图后自动复制到剪贴板" : "截图后不再自动复制");
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        var count = _context.Data.ShotCache.Count;
        if (count == 0)
        {
            _context.Toast("临时截图本来就是空的");
            return;
        }

        var extra = _context.Data.Settings.ShotCacheArchive ? "；已存档的原图不受影响" : string.Empty;
        if (!_context.Confirm("清空截图？", $"临时预览里的 {count} 条会全部删掉{extra}。", "清空")) return;

        _context.Data.ClearShotCache();
        _context.Data.Save();
        Reload();
        _context.Toast("临时截图已清空");
    }
}
