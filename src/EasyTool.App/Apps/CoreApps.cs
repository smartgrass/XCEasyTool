using System.Windows;
using EasyTool.App.Views;
using EasyTool.Core.Apps;
using EasyTool.Core.Models;

namespace EasyTool.App.Apps;

/// <summary>应用元数据的通用实现。</summary>
public abstract class BaseApp : IApp
{
    protected BaseApp(string id, string name, string glyph, string from, string to, int order,
        string desc, bool enabled = true, string iconName = "")
    {
        Id = id;
        Name = name;
        Glyph = glyph;
        IconName = iconName;
        GradientFrom = from;
        GradientTo = to;
        Order = order;
        Desc = desc;
        DefaultEnabled = enabled;
    }

    public string Id { get; }
    public string Name { get; }
    public string Glyph { get; }
    public string IconName { get; }
    public string GradientFrom { get; }
    public string GradientTo { get; }
    public int Order { get; }
    public string Desc { get; }
    public bool DefaultEnabled { get; }

    public abstract FrameworkElement CreateView(IAppContext context);
}

/// <summary>剪切板：分组收纳文字与图片。</summary>
public sealed class ClipboardApp : BaseApp
{
    public ClipboardApp()
        : base(AppIds.Clipboard, "剪切板", "📋", "#2B6CF6", "#6EA8FF", 10, "分组收文字与图片", true, "clipboard")
    {
    }

    public override FrameworkElement CreateView(IAppContext context) => new ClipboardView(context);
}

/// <summary>快速启动：把文件或文件夹拖进来当快捷方式。</summary>
public sealed class QuickLaunchApp : BaseApp
{
    public QuickLaunchApp()
        : base(AppIds.Quick, "快速启动", "🚀", "#E8663D", "#F5A26B", 15, "拖文件进来当快捷方式", true, "quick")
    {
    }

    public override FrameworkElement CreateView(IAppContext context) => new QuickLaunchView(context);
}

/// <summary>模拟点击：一个键绑一个坐标，按一下就点。</summary>
public sealed class ClickerApp : BaseApp
{
    public ClickerApp()
        : base(AppIds.Clicker, "模拟点击", "🖱️", "#5B8DEF", "#8B6CF6", 25, "一个键点一个位置", true, "clicker")
    {
    }

    public override FrameworkElement CreateView(IAppContext context) => new ClickerView(context);
}

/// <summary>截图：框选屏幕区域。</summary>
public sealed class ScreenshotApp : BaseApp
{
    public ScreenshotApp()
        : base(AppIds.Screenshot, "截图", "✂️", "#22B07D", "#5FD3A3", 20, "框选屏幕任意区域", true, "screenshot")
    {
    }

    public override FrameworkElement CreateView(IAppContext context) => new ScreenshotView(context);
}

/// <summary>图片：浏览收集到的图片。</summary>
public sealed class ImageApp : BaseApp
{
    public ImageApp()
        : base(AppIds.Image, "图片", "🖼️", "#7B5BD6", "#A98BEB", 30, "所有图片与截图", true, "image")
    {
    }

    public override FrameworkElement CreateView(IAppContext context) => new ImageView(context);
}

/// <summary>翻译：中英互译。</summary>
public sealed class TranslateApp : BaseApp
{
    public TranslateApp()
        : base(AppIds.Translate, "翻译", "🌐", "#F0842B", "#F7B267", 40, "百度翻译 · ⚙ 里配密钥", true, "translate")
    {
    }

    public override FrameworkElement CreateView(IAppContext context) => new TranslateView(context);
}

/// <summary>应用管理：启停内置应用。</summary>
public sealed class AppsApp : BaseApp
{
    public AppsApp()
        : base(AppIds.Apps, "应用管理", "🧩", "#4A5568", "#7A8798", 90, "启停内置应用", true, "apps")
    {
    }

    public override FrameworkElement CreateView(IAppContext context) => new AppManagerView(context);
}

