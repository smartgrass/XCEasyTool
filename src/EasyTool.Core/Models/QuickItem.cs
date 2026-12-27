using System;

namespace EasyTool.Core.Models;

/// <summary>快速启动自己的分组默认值（与剪切板分组互不影响）。</summary>
public static class QuickGroupDefaults
{
    public const string DefaultId = "qg0";
}

/// <summary>快速启动里的一个快捷方式（指向文件、文件夹或程序）。</summary>
public sealed class QuickItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>所属分组 id。</summary>
    public string GroupId { get; set; } = QuickGroupDefaults.DefaultId;

    /// <summary>完整路径。文件、文件夹、程序都走这里。</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>自定义标题；为空时用文件名（不含扩展名）。</summary>
    public string? Title { get; set; }

    /// <summary>显示顺序，越小越前。</summary>
    public int Order { get; set; }

    /// <summary>界面上显示的标题。</summary>
    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Title)) return Title!.Trim();

            var trimmed = Path.TrimEnd('\\', '/');
            var slash = trimmed.LastIndexOfAny(new[] { '\\', '/' });
            var name = slash >= 0 ? trimmed[(slash + 1)..] : trimmed;

            if (string.IsNullOrEmpty(name)) return Path;

            // 文件夹没有扩展名；文件去掉扩展名，扩展名交给徽标显示
            var dot = name.LastIndexOf('.');
            return dot > 0 ? name[..dot] : name;
        }
    }
}
