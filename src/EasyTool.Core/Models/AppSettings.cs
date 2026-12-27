using System;

namespace EasyTool.Core.Models;

/// <summary>主页某个功能页（应用）的标识。</summary>
public static class AppIds
{
    public const string Clipboard = "core.clipboard";
    public const string Quick = "core.quick";
    public const string Screenshot = "core.screenshot";
    public const string Image = "core.image";
    public const string Translate = "core.translate";
    public const string Apps = "core.apps";
    public const string Clicker = "core.clicker";
}

/// <summary>启动页策略。</summary>
public enum StartMode
{
    /// <summary>每次启动停在主页。</summary>
    Home = 0,

    /// <summary>进入上一次停留的应用。</summary>
    Last = 1,

    /// <summary>固定进入指定应用。</summary>
    App = 2
}

/// <summary>窗口位置与尺寸的记忆。</summary>
public sealed class WindowPlacement
{
    public double Width { get; set; } = 340;
    public double Height { get; set; } = 600;
    public double? Left { get; set; }
    public double? Top { get; set; }
}

/// <summary>翻译的配置（密钥为 DPAPI 密文）。</summary>
public sealed class TranslateSettings
{
    public string AppId { get; set; } = string.Empty;

    /// <summary>DPAPI(CurrentUser) 加密后的 Base64。</summary>
    public string KeyProtected { get; set; } = string.Empty;

    /// <summary>zh2en / en2zh，记住上次方向。</summary>
    public string Direction { get; set; } = "zh2en";
}

/// <summary>全部持久化设置。</summary>
public sealed class AppSettings
{
    public StartMode StartMode { get; set; } = StartMode.Home;

    public string? StartAppId { get; set; }

    public string? LastAppId { get; set; }

    public bool Topmost { get; set; } = true;

    public int EntryLimit { get; set; } = 500;

    /// <summary>被关闭的应用 Id 列表。</summary>
    public System.Collections.Generic.List<string> DisabledApps { get; set; } = new();

    /// <summary>壁纸白色蒙版不透明度 0~1。</summary>
    public double VeilOpacity { get; set; } = 0.55;

    /// <summary>壁纸文件夹；启动时从中随机取一张。</summary>
    public string? WallpaperDir { get; set; }

    /// <summary>主题：light / dark（旧版本存过 custom，读到时按背景明暗归到这两档）。</summary>
    public string ThemeMode { get; set; } = "light";

    /// <summary>标题栏亮暗，独立于主题：#FBFBFC（亮）/ #1E2125（暗）。</summary>
    public string ThemeTitleBar { get; set; } = "#FBFBFC";

    /// <summary>旧版「自定义」主题留下的背景色，只在迁移旧配置时读一次，之后不再写。</summary>
    public string? ThemeBackground { get; set; }

    public TranslateSettings Translate { get; set; } = new();

    // ---------------------------------------------------------------- 截图

    /// <summary>截图页「最近截图」最多留几条（1–10，默认 3）。</summary>
    public int ShotCacheCapacity { get; set; } = 3;

    /// <summary>临时截图按自然日保留几天（1 = 当天，默认）；每张仍至少留 3 小时。</summary>
    public int ShotCacheDays { get; set; } = 1;

    /// <summary>截图同时存入「图片」页做长期存档（关掉后只留临时预览）。</summary>
    public bool ShotCacheArchive { get; set; } = true;

    /// <summary>截完自动复制到系统剪贴板。</summary>
    public bool ShotCacheAutoCopy { get; set; } = true;

    // ---------------------------------------------------------------- 模拟点击

    /// <summary>模拟点击的总开关：关掉后所有触发键都不响应。</summary>
    public bool ClickerEnabled { get; set; } = true;

    /// <summary>点完把光标还原到原来的位置。</summary>
    public bool ClickerRestoreCursor { get; set; } = true;

    /// <summary>鼠标跳到目标点后、按下前的等待（毫秒），给目标窗口反应时间。</summary>
    public int ClickerDelayMs { get; set; } = 20;

    /// <summary>急停键，默认 F12；改过之后钩子里按这个键才算急停。</summary>
    public string ClickerStopKey { get; set; } = "F12";

    /// <summary>允许无修饰的单键触发；关掉后必须带 Ctrl / Alt / Shift 才响应。</summary>
    public bool ClickerAllowSingleKey { get; set; } = true;

    /// <summary>点击时在目标点画一圈涟漪（看得见点到了哪）。</summary>
    public bool ClickerShowClickEffect { get; set; } = true;

    /// <summary>在点键的屏幕坐标中心悬浮一颗「模拟键」（平时点击穿透，编辑模式可拖）。</summary>
    public bool ClickerShowFloatKeys { get; set; } = true;

    /// <summary>模拟键整体透明度（0.3–1.0，默认 1）。</summary>
    public double ClickerFloatOpacity { get; set; } = 1.0;

    /// <summary>当前生效的点键分组；只有这个分组里的点键会挂到热键上。</summary>
    public string ClickerGroupId { get; set; } = ClickGroupDefaults.DefaultId;

    public WindowPlacement Win { get; set; } = new();

    public bool IsAppEnabled(string appId) => !DisabledApps.Contains(appId);

    public void SetAppEnabled(string appId, bool enabled)
    {
        if (enabled) DisabledApps.Remove(appId);
        else if (!DisabledApps.Contains(appId)) DisabledApps.Add(appId);
    }
}
