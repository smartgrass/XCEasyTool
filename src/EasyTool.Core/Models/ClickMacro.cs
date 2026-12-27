using System;
using System.Collections.Generic;
using System.Linq;

namespace EasyTool.Core.Models;

/// <summary>宏里的一个事件（只记按键与点击，不记鼠标移动轨迹）。</summary>
public class MacroEvent
{
    /// <summary>相对录制开始的毫秒数。</summary>
    public int T { get; set; }

    /// <summary>down / up / keydown / keyup / wheel。</summary>
    public string Kind { get; set; } = "down";

    public int X { get; set; }

    public int Y { get; set; }

    /// <summary>left / right / middle / x1 / x2。</summary>
    public string Button { get; set; } = "left";

    /// <summary>键盘事件的虚拟键码。</summary>
    public int Vk { get; set; }

    /// <summary>滚轮增量。</summary>
    public int Delta { get; set; }

    public bool IsMouse => Kind is "down" or "up" or "wheel";

    public string Describe() => Kind switch
    {
        "down" => $"鼠标{ButtonName(Button)}按下 ({X}, {Y})",
        "up" => $"鼠标{ButtonName(Button)}抬起 ({X}, {Y})",
        "wheel" => $"滚轮 {(Delta > 0 ? "上" : "下")} ({X}, {Y})",
        "keydown" => $"按键按下 {KeyName(Vk)}",
        "keyup" => $"按键抬起 {KeyName(Vk)}",
        _ => Kind
    };

    public static string ButtonName(string? button) => button switch
    {
        "right" => "右键",
        "middle" => "中键",
        "x1" => "侧键1",
        "x2" => "侧键2",
        _ => "左键"
    };

    /// <summary>VK 转可读名字（只做常见键，其余给 VK 码）。</summary>
    public static string KeyName(int vk)
    {
        if (vk >= 0x30 && vk <= 0x5A) return ((char)vk).ToString();
        if (vk >= 0x60 && vk <= 0x69) return "小键盘" + (vk - 0x60);
        return vk switch
        {
            0x08 => "Backspace",
            0x09 => "Tab",
            0x0D => "Enter",
            0x1B => "Esc",
            0x20 => "Space",
            0x25 => "←",
            0x26 => "↑",
            0x27 => "→",
            0x28 => "↓",
            0x2E => "Delete",
            >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
            _ => "VK" + vk
        };
    }
}

/// <summary>一个录好的宏。</summary>
public class ClickMacro
{
    public string Id { get; set; } = "m" + Guid.NewGuid().ToString("N")[..8];

    public string Name { get; set; } = "新录制.macro";

    public List<MacroEvent> Events { get; set; } = new();

    /// <summary>录制总时长（毫秒）。</summary>
    public int DurationMs { get; set; }

    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm");

    public int Order { get; set; }

    public string Summary => $"{Events.Count} 个事件 · {DurationMs / 1000.0:0.0} s";

    /// <summary>把事件按时间截断到最后一条，避免尾部空等。</summary>
    public void TrimDuration()
    {
        DurationMs = Events.Count == 0 ? 0 : Events.Max(e => e.T);
    }
}
