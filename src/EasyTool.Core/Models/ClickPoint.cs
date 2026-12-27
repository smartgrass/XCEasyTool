using System;

namespace EasyTool.Core.Models;

/// <summary>模拟点击的点键分组默认值（与剪切板 / 快速启动的分组各自独立）。</summary>
public static class ClickGroupDefaults
{
    public const string DefaultId = "cg0";
}

/// <summary>模拟点击的一个「点键」：按触发键就在指定坐标点一下。</summary>
public sealed class ClickPoint
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>所属分组；只有当前分组里的点键会挂到热键上。</summary>
    public string GroupId { get; set; } = ClickGroupDefaults.DefaultId;

    /// <summary>方格上显示的名字。</summary>
    public string Name { get; set; } = "点键";

    /// <summary>
    /// 触发键。支持 "J"、"F1"、"Ctrl+3"、"Shift+Alt+K"、"X1"（鼠标侧键 1）、"X2"、"中键"。
    /// </summary>
    public string Key { get; set; } = string.Empty;

    public int X { get; set; }

    public int Y { get; set; }

    /// <summary>left / right / middle / double。</summary>
    public string Button { get; set; } = "left";

    /// <summary>点几次（1~99）。</summary>
    public int Count { get; set; } = 1;

    /// <summary>多次点击之间的间隔（毫秒）。</summary>
    public int IntervalMs { get; set; } = 80;

    public bool Enabled { get; set; } = true;

    public string Note { get; set; } = string.Empty;

    /// <summary>列表顺序（只做位置镜像）。</summary>
    public int Order { get; set; }

    public string ButtonText => Button switch
    {
        "right" => "右键",
        "middle" => "中键",
        "double" => "双击左键",
        _ => "左键"
    };
}
