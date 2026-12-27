using System;

namespace EasyTool.Core.Models;

/// <summary>截图页「最近截图」里的一条临时记录（默认只留当天最近 3 条）。</summary>
public sealed class ShotCacheItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>相对 data 目录的 PNG 路径。</summary>
    public string FilePath { get; set; } = string.Empty;

    public int Width { get; set; }

    public int Height { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    /// <summary>是否同时写进了「图片」页：存档的那份归 Entry 管，临时预览删它不动文件。</summary>
    public bool Archived { get; set; }
}
