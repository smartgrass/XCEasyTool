using System.Windows;
using EasyTool.Core.Storage;

namespace EasyTool.Core.Apps;

/// <summary>一个内置功能页（主页上的一个图标）。</summary>
public interface IApp
{
    string Id { get; }

    string Name { get; }

    /// <summary>图标字形（没有 <see cref="IconName"/> 时退化成文字图标）。</summary>
    string Glyph { get; }

    /// <summary>图标资源名：`Assets\icons\{IconName}.png`（与 v8 原型同一套 emoji 图）。</summary>
    string IconName { get; }

    /// <summary>图标渐变起始色。</summary>
    string GradientFrom { get; }

    /// <summary>图标渐变结束色。</summary>
    string GradientTo { get; }

    /// <summary>一句话说明（应用管理列表里显示）。</summary>
    string Desc { get; }

    int Order { get; }

    bool DefaultEnabled { get; }

    /// <summary>创建应用页面的内容区。</summary>
    FrameworkElement CreateView(IAppContext context);
}

/// <summary>宿主提供给应用的上下文。</summary>
public interface IAppContext
{
    DataStore Data { get; }

    /// <summary>全部内置应用（按顺序）。</summary>
    System.Collections.Generic.IReadOnlyList<IApp> Apps { get; }

    /// <summary>底部轻提示。</summary>
    void Toast(string message);

    /// <summary>二次确认。</summary>
    bool Confirm(string title, string message, string okText);

    /// <summary>单行文本输入，取消返回 null。</summary>
    string? Prompt(string title, string? initial);

    /// <summary>多行文本编辑（内容不允许为空），取消返回 null。</summary>
    string? PromptMultiline(string title, string text);

    /// <summary>从系统剪贴板收一条内容到剪切板当前分组。</summary>
    void PasteFromClipboard();

    /// <summary>重新随机一张壁纸并应用到主页。</summary>
    void RefreshWallpaper();

    /// <summary>清掉壁纸文件夹设置与缓存，主页回到内置底色。</summary>
    void ClearWallpaper();

    /// <summary>生成一张内置示例壁纸并应用（壁纸文件夹不可用时用）。</summary>
    void UseDemoWallpaper();

    /// <summary>按 id 打开某个应用页（设置里跳应用管理用）。</summary>
    void OpenApp(string appId);

    /// <summary>主页数据变化时重新绘制主页。</summary>
    void InvalidateHome();
}
