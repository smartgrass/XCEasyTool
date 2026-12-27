using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using EasyTool.App.Services;
using EasyTool.Core.Apps;
using EasyTool.Core.Models;

namespace EasyTool.App.Views;

public partial class SettingsView : UserControl
{
    private readonly IAppContext _context;
    private bool _loading;

    public SettingsView(IAppContext context)
    {
        InitializeComponent();

        _context = context;
        _loading = true;
        LoadValues();
        LoadTheme();
        _loading = false;

        Unloaded += (_, _) => _context.Data.Save();
    }

    // ---------------------------------------------------------------- 主题

    private void LoadTheme()
    {
        ApplyChipState();
    }

    private void ApplyChipState()
    {
        var settings = _context.Data.Settings;
        var mode = Theme.NormalizeMode(settings);
        var title = Theme.NormalizeTitle(settings.ThemeTitleBar);

        StyleChip(ThemeLight, mode == Theme.Light);
        StyleChip(ThemeDark, mode == Theme.Dark);

        StyleChip(TitleLight, title == Theme.TitleLight);
        StyleChip(TitleDark, title == Theme.TitleDark);
    }

    private static void StyleChip(Button chip, bool selected)
    {
        if (selected)
        {
            chip.Background = Theme.Res("PrimaryWeakBrush");
            chip.BorderBrush = Theme.Res("PrimaryBrush");
            chip.Foreground = Theme.Res("PrimaryBrush");
            chip.FontWeight = FontWeights.SemiBold;
        }
        else
        {
            chip.Background = Theme.Res("CardBg");
            chip.BorderBrush = Theme.Res("InputBorderBrush");
            chip.Foreground = Theme.Res("SubTextBrush");
            chip.FontWeight = FontWeights.Normal;
        }
    }

    /// <summary>切主题 / 标题栏：写设置 → 重新上色 → 刷新本页选中态（界面走 DynamicResource，会自动跟着变）。</summary>
    private void ApplyThemeChange()
    {
        _context.Data.Save();
        Theme.Apply(_context.Data.Settings);
        ApplyChipState();
    }

    private void ThemeLight_Click(object sender, RoutedEventArgs e) => SetThemeMode(Theme.Light);

    private void ThemeDark_Click(object sender, RoutedEventArgs e) => SetThemeMode(Theme.Dark);

    private void TitleLight_Click(object sender, RoutedEventArgs e) => SetTitleBar(Theme.TitleLight);

    private void TitleDark_Click(object sender, RoutedEventArgs e) => SetTitleBar(Theme.TitleDark);

    private void SetThemeMode(string mode)
    {
        var settings = _context.Data.Settings;
        if (string.Equals(Theme.NormalizeMode(settings), mode, StringComparison.OrdinalIgnoreCase)) return;

        settings.ThemeMode = mode;
        ApplyThemeChange();
    }

    private void SetTitleBar(string hex)
    {
        var settings = _context.Data.Settings;
        if (string.Equals(Theme.NormalizeTitle(settings.ThemeTitleBar), hex, StringComparison.OrdinalIgnoreCase)) return;

        settings.ThemeTitleBar = hex;
        ApplyThemeChange();
    }

    private void LoadValues()
    {
        var settings = _context.Data.Settings;

        RadioHome.IsChecked = settings.StartMode == StartMode.Home;
        RadioLast.IsChecked = settings.StartMode == StartMode.Last;
        RadioApp.IsChecked = settings.StartMode == StartMode.App;

        StartAppBox.ItemsSource = _context.Apps;
        StartAppBox.SelectedItem = FindApp(settings.StartAppId) ?? FindApp(AppIds.Clipboard);
        StartAppBox.IsEnabled = settings.StartMode == StartMode.App;
        PickRow.Visibility = settings.StartMode == StartMode.App ? Visibility.Visible : Visibility.Collapsed;

        WallpaperPathText.Text = string.IsNullOrWhiteSpace(settings.WallpaperDir)
            ? "未设置壁纸文件夹 · 当前使用默认渐变"
            : settings.WallpaperDir;
        WallpaperPathText.ToolTip = settings.WallpaperDir;

        VeilSlider.Value = Math.Round(Math.Clamp(settings.VeilOpacity, 0, 1) * 100);
        VeilValueText.Text = $"{(int)VeilSlider.Value}%";

        LimitText.Text = $"{settings.EntryLimit} 条";
        TopmostSwitch.IsChecked = settings.Topmost;

        DataPathText.Text = _context.Data.Root;
        DataPathText.ToolTip = _context.Data.Root;

        UpdateSizeText();
        UpdateSummary();
    }

    private void UpdateSizeText()
    {
        if (_context is Window window)
        {
            SizeText.Text = $"{Math.Round(window.Width)} × {Math.Round(window.Height)}";
        }
    }

    private void UpdateSummary()
    {
        var settings = _context.Data.Settings;
        var text = settings.StartMode switch
        {
            StartMode.Last => "下次启动：进入上一次停留的应用",
            StartMode.App => $"下次启动：直接进入「{FindApp(settings.StartAppId)?.Name ?? "剪切板"}」",
            _ => "下次启动：进入主页"
        };

        if (!string.IsNullOrWhiteSpace(settings.WallpaperDir))
        {
            text += " · 壁纸已设置";
        }

        SummaryText.Text = text;
    }

    private IApp? FindApp(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var app in _context.Apps)
        {
            if (app.Id == id) return app;
        }
        return null;
    }

    // ---------------------------------------------------------------- 启动页

    private void StartMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;

        var settings = _context.Data.Settings;
        if (RadioHome.IsChecked == true) settings.StartMode = StartMode.Home;
        else if (RadioLast.IsChecked == true) settings.StartMode = StartMode.Last;
        else settings.StartMode = StartMode.App;

        PickRow.Visibility = settings.StartMode == StartMode.App ? Visibility.Visible : Visibility.Collapsed;
        StartAppBox.IsEnabled = settings.StartMode == StartMode.App;

        if (settings.StartMode == StartMode.App && string.IsNullOrEmpty(settings.StartAppId))
        {
            var first = FindApp(AppIds.Clipboard) ?? (_context.Apps.Count > 0 ? _context.Apps[0] : null);
            if (first != null)
            {
                settings.StartAppId = first.Id;
                StartAppBox.SelectedItem = first;
            }
        }

        _context.Data.Save();
        UpdateSummary();
    }

    private void StartAppBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (StartAppBox.SelectedItem is not IApp app) return;

        _context.Data.Settings.StartAppId = app.Id;
        _context.Data.Save();
        UpdateSummary();
    }

    // ---------------------------------------------------------------- 壁纸

    private void PickWallpaperFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择存放壁纸的文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };

        var current = _context.Data.Settings.WallpaperDir;
        if (!string.IsNullOrWhiteSpace(current) && System.IO.Directory.Exists(current))
        {
            dialog.SelectedPath = current;
        }

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        _context.Data.Settings.WallpaperDir = dialog.SelectedPath;
        _context.Data.Save();

        WallpaperPathText.Text = dialog.SelectedPath;
        WallpaperPathText.ToolTip = dialog.SelectedPath;
        _context.RefreshWallpaper();
        UpdateSummary();
    }

    private void RandomWallpaper_Click(object sender, RoutedEventArgs e) => _context.RefreshWallpaper();

    private void ClearWallpaper_Click(object sender, RoutedEventArgs e)
    {
        _context.ClearWallpaper();
        WallpaperPathText.Text = "未设置壁纸文件夹 · 当前使用默认渐变";
        WallpaperPathText.ToolTip = null;
        UpdateSummary();
    }

    private void DemoWallpaper_Click(object sender, MouseButtonEventArgs e)
    {
        _context.UseDemoWallpaper();
        WallpaperPathText.Text = "示例壁纸（内置生成）";
        WallpaperPathText.ToolTip = _context.Data.Settings.WallpaperDir;
        UpdateSummary();
    }

    private void VeilSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (VeilValueText == null) return;
        VeilValueText.Text = $"{(int)e.NewValue}%";
        if (_loading) return;

        _context.Data.Settings.VeilOpacity = e.NewValue / 100.0;
    }

    // ---------------------------------------------------------------- 窗口 / 数据

    private void EditLimit_Click(object sender, MouseButtonEventArgs e)
    {
        var current = _context.Data.Settings.EntryLimit.ToString();
        var input = _context.Prompt("条目上限（50 – 2000）", current);
        if (input == null) return;

        if (!int.TryParse(input.Trim(), out var value) || value < 50 || value > 2000)
        {
            _context.Toast("请输入 50 – 2000 之间的整数");
            return;
        }

        _context.Data.Settings.EntryLimit = value;
        _context.Data.Save();
        LimitText.Text = $"{value} 条";
        _context.Toast($"条目上限已改为 {value}");
    }

    private void Topmost_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = TopmostSwitch.IsChecked == true;
        _context.Data.Settings.Topmost = on;
        if (_context is Window window) window.Topmost = on;
        _context.Data.Save();
    }

    private void ResetWindowSize_Click(object sender, MouseButtonEventArgs e)
    {
        if (_context is MainWindow main)
        {
            main.ResetWindowSize();
            UpdateSizeText();
            _context.Toast("窗口大小已恢复默认");
        }
    }

    private void OpenApps_Click(object sender, MouseButtonEventArgs e) => _context.OpenApp(AppIds.Apps);

    private void OpenDataFolder_Click(object sender, MouseButtonEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "\"" + _context.Data.Root + "\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _context.Toast("打开失败：" + ex.Message);
        }
    }
}
