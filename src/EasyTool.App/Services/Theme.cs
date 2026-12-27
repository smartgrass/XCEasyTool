using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using EasyTool.Core.Models;

namespace EasyTool.App.Services;

/// <summary>
/// 主题（白色 / 暗色）+ 独立的标题栏亮暗。所有配色都写进 Application.Resources 的同名键，
/// 界面里统一用 DynamicResource 引用，切换时直接替换画刷即时生效。
/// </summary>
public static class Theme
{
    public const string Light = "light";
    public const string Dark = "dark";

    /// <summary>标题栏只有亮、暗两档，跟主题（白/暗）互不影响，标题栏里的文字按底色自动反色。</summary>
    public const string TitleLight = "#FBFBFC";
    public const string TitleDark = "#1E2125";

    private static Color Primary => Color.FromRgb(0x2B, 0x6C, 0xF6);

    /// <summary>把任意存过的标题栏颜色归到亮 / 暗两档。</summary>
    public static string NormalizeTitle(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return TitleLight;
        return Luma(Hex(hex)) >= 0.5 ? TitleLight : TitleDark;
    }

    /// <summary>把旧的 custom 主题按当时的背景明暗归到白色 / 暗色，并写回设置。</summary>
    public static string NormalizeMode(AppSettings settings)
    {
        var mode = (settings.ThemeMode ?? Light).ToLowerInvariant();
        if (mode != "custom")
        {
            // 旧版遗留的自定义背景色不再使用，读到就清掉
            settings.ThemeBackground = null;
            return mode == Dark ? Dark : Light;
        }

        mode = Luma(Hex(settings.ThemeBackground ?? "#F5F6F7")) < 0.5 ? Dark : Light;
        settings.ThemeMode = mode;
        settings.ThemeBackground = null;
        return mode;
    }

    /// <summary>按设置生成/替换全部颜色画刷。</summary>
    public static void Apply(AppSettings settings)
    {
        var mode = NormalizeMode(settings);

        // 旧的 custom 设置已经在上面归到两档，顺手把标题栏也归到亮 / 暗
        settings.ThemeTitleBar = NormalizeTitle(settings.ThemeTitleBar);

        var map = Build(mode, settings.ThemeTitleBar);
        _isDark = Luma(map["WindowBg"]) < 0.5;

        var app = Application.Current;
        if (app == null) return;

        foreach (var pair in map)
        {
            var brush = new SolidColorBrush(pair.Value);
            brush.Freeze();
            app.Resources[pair.Key] = brush;
        }

        EasyTool.Core.Storage.Log.Info(
            $"主题应用: mode={mode} dark={_isDark} title={map["TitleBarBg"]} window={map["WindowBg"]} text={map["TextBrush"]}");
    }

    /// <summary>取当前主题下的画刷（代码里现搭的界面用）。</summary>
    public static Brush Res(string key) => Res(key, Brushes.Black);

    private static bool _isDark;

    /// <summary>当前主题是不是深色底（代码里挑颜色时用）。</summary>
    public static bool IsDark => _isDark;

    /// <summary>按强调色做一块浅底（深色主题下是低透明度的同色，浅色主题下是淡化同色）。</summary>
    public static Brush Tint(string accentHex, double strength = 0.14)
    {
        var accent = Hex(accentHex);
        Color color;
        if (_isDark)
        {
            color = Color.FromArgb((byte)Math.Round(Math.Clamp(strength, 0, 1) * 255), accent.R, accent.G, accent.B);
        }
        else
        {
            var card = Hex("#FFFFFF");
            var mixed = Mix(card, accent, Math.Clamp(strength, 0, 1));
            color = mixed;
        }

        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>强调色本身：深色主题下提亮一点保证可读。</summary>
    public static Brush Accent(string accentHex)
    {
        var accent = Hex(accentHex);
        var color = _isDark ? Mix(accent, Colors.White, 0.45) : accent;
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static Brush Res(string key, Brush fallback)
    {
        if (Application.Current?.TryFindResource(key) is Brush brush) return brush;
        return fallback;
    }

    /// <summary>白色主题两档底之上的标题栏配色：标题栏单独选亮 / 暗都能正常读。</summary>
    public static Dictionary<string, Color> Build(string? mode, string? titleHex)
    {
        mode = (mode ?? Light).ToLowerInvariant();
        var palette = mode == Dark ? DarkPalette() : LightPalette();
        ApplyTitleBar(palette, titleHex);
        return palette;
    }

    /// <summary>标题栏底与标题栏内文字：深底配浅字、浅底配深字，不受正文颜色影响。</summary>
    private static void ApplyTitleBar(Dictionary<string, Color> palette, string? titleHex)
    {
        var title = Hex(NormalizeTitle(titleHex));
        var titleText = Luma(title) < 0.5 ? Hex("#E8EAED") : Hex("#1F2329");

        palette["TitleBarBg"] = title;
        palette["TitleTextBrush"] = titleText;
        palette["TitleHoverBrush"] = Mix(title, titleText, 0.10);
    }

    private static Dictionary<string, Color> LightPalette() => new()
    {
        ["WindowBg"] = Hex("#F5F6F7"),
        ["TitleBarBg"] = Hex(TitleLight),
        ["TitleTextBrush"] = Hex("#1F2329"),
        ["TitleHoverBrush"] = Hex("#E9EBEF"),
        ["CardBg"] = Hex("#FFFFFF"),
        ["DialogBg"] = Hex("#FFFFFF"),
        ["InputBg"] = Hex("#FFFFFF"),
        ["LineBrush"] = Hex("#EDEFF2"),
        ["TextBrush"] = Hex("#1F2329"),
        ["SubTextBrush"] = Hex("#8A9099"),
        ["PrimaryBrush"] = Hex("#2B6CF6"),
        ["PrimaryWeakBrush"] = Hex("#E8F0FF"),
        ["DangerBrush"] = Hex("#E5484D"),
        ["HoverBrush"] = Hex("#E9EBEF"),
        ["PressedBrush"] = Hex("#DDE3EC"),
        ["InputBorderBrush"] = Hex("#DDE1E8"),
        ["SwitchOffBrush"] = Hex("#D6DBE3"),
        ["ScrollThumbBrush"] = Hex("#C4C9D1"),
        ["SoftBgBrush"] = Hex("#EFF3FA"),
        ["SoftBorderBrush"] = Hex("#E1E9F8"),
        ["SoftTextBrush"] = Hex("#6B7380"),
        ["ToastBgBrush"] = Color.FromArgb(0xE6, 0x1F, 0x23, 0x29),
        ["DialogMaskBrush"] = Color.FromArgb(0x66, 0x00, 0x00, 0x00),
        ["ShadowBrush"] = Color.FromArgb(0x26, 0x00, 0x00, 0x00)
    };

    private static Dictionary<string, Color> DarkPalette() => new()
    {
        ["WindowBg"] = Hex("#17191C"),
        ["TitleBarBg"] = Hex(TitleDark),
        ["TitleTextBrush"] = Hex("#E8EAED"),
        ["TitleHoverBrush"] = Hex("#2C3037"),
        ["CardBg"] = Hex("#23262B"),
        ["DialogBg"] = Hex("#23262B"),
        ["InputBg"] = Hex("#1C1F24"),
        ["LineBrush"] = Hex("#2E3238"),
        ["TextBrush"] = Hex("#E8EAED"),
        ["SubTextBrush"] = Hex("#8B9199"),
        ["PrimaryBrush"] = Hex("#4B87FF"),
        ["PrimaryWeakBrush"] = Hex("#22314A"),
        ["DangerBrush"] = Hex("#FF6B6B"),
        ["HoverBrush"] = Hex("#2C3037"),
        ["PressedBrush"] = Hex("#343941"),
        ["InputBorderBrush"] = Hex("#3A3F46"),
        ["SwitchOffBrush"] = Hex("#3E444C"),
        ["ScrollThumbBrush"] = Hex("#4A5058"),
        ["SoftBgBrush"] = Hex("#1F2429"),
        ["SoftBorderBrush"] = Hex("#2C3238"),
        ["SoftTextBrush"] = Hex("#9AA2AC"),
        ["ToastBgBrush"] = Color.FromArgb(0xE6, 0x2E, 0x33, 0x3A),
        ["DialogMaskBrush"] = Color.FromArgb(0x99, 0x00, 0x00, 0x00),
        ["ShadowBrush"] = Color.FromArgb(0x66, 0x00, 0x00, 0x00)
    };

    /// <summary>主页在没有壁纸时的主题渐变底（浅色是淡蓝渐变，深色是深色渐变）。</summary>
    public static Brush HomeBackdrop()
    {
        var bg = (Res("WindowBg") as SolidColorBrush)?.Color ?? Colors.WhiteSmoke;
        var accent = (Res("PrimaryBrush") as SolidColorBrush)?.Color ?? Primary;

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.08, 0),
            EndPoint = new Point(0.92, 1)
        };
        brush.GradientStops.Add(new GradientStop(Mix(bg, accent, 0.14), 0));
        brush.GradientStops.Add(new GradientStop(bg, 0.42));
        brush.GradientStops.Add(new GradientStop(Mix(bg, accent, 0.06), 1));
        brush.Freeze();
        return brush;
    }

    public static Color Hex(string value)
    {
        try
        {
            if (ColorConverter.ConvertFromString(value) is Color color) return color;
        }
        catch
        {
            // 解析失败用中性色兜底
        }
        return Color.FromRgb(0x80, 0x80, 0x80);
    }

    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    private static Color Mix(Color from, Color to, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round(from.R + (to.R - from.R) * t),
            (byte)Math.Round(from.G + (to.G - from.G) * t),
            (byte)Math.Round(from.B + (to.B - from.B) * t));
    }

    private static double Luma(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
}
