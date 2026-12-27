using System;
using System.Text.Json.Serialization;

namespace EasyTool.Core.Models;

/// <summary>条目类型。</summary>
public enum EntryKind
{
    Text = 0,
    Image = 1,
    Screenshot = 2
}

/// <summary>剪切板里的一条内容。</summary>
public sealed class Entry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>所属分组。</summary>
    public string GroupId { get; set; } = EntryGroup.DefaultId;

    public EntryKind Kind { get; set; } = EntryKind.Text;

    public string Text { get; set; } = string.Empty;

    /// <summary>相对 data 目录的图片路径。</summary>
    public string? FilePath { get; set; }

    /// <summary>clipboard / drag / screenshot。</summary>
    public string Source { get; set; } = "clipboard";

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    public bool Pinned { get; set; }

    [JsonIgnore]
    public bool IsImage => Kind != EntryKind.Text;

    [JsonIgnore]
    public string TimeText => CreatedAt.LocalDateTime.ToString("HH:mm");

    [JsonIgnore]
    public string SourceText => Source switch
    {
        "drag" => "拖入",
        "screenshot" => "截图",
        _ => "剪贴板"
    };
}

/// <summary>剪切板分组。</summary>
public sealed class EntryGroup
{
    public const string DefaultId = "g0";

    /// <summary>截图专用分组 Id：不进分组胶囊、不算条目上限展示，只在「图片」页可见。</summary>
    public const string ScreenshotId = "shot";

    public string Id { get; set; } = DefaultId;

    public string Name { get; set; } = "默认";

    public int Order { get; set; }

    public EntryGroup() { }

    public EntryGroup(string id, string name, int order)
    {
        Id = id;
        Name = name;
        Order = order;
    }
}
