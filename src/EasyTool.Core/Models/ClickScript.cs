using System;
using System.Collections.Generic;

namespace EasyTool.Core.Models;

/// <summary>脚本里一步的动作类型。</summary>
public enum StepKind
{
    /// <summary>点击某个坐标（或引用一个点键）。</summary>
    Click = 0,

    /// <summary>等待一段时间（可给随机上限）。</summary>
    Wait = 1,

    /// <summary>发一个按键 / 组合键，如 Ctrl+V。</summary>
    Key = 2,

    /// <summary>把下面连续的几步重复若干次（遇到下一个 Loop 或脚本结尾结束）。</summary>
    Loop = 3,

    /// <summary>备注，不执行。</summary>
    Note = 4
}

/// <summary>脚本的一步。</summary>
public class ClickStep
{
    public StepKind Kind { get; set; } = StepKind.Click;

    /// <summary>点击引用的点键 Id（为空时用自带的 X / Y）。</summary>
    public string? PointId { get; set; }

    public int X { get; set; }

    public int Y { get; set; }

    /// <summary>left / right / middle / double。</summary>
    public string Button { get; set; } = "left";

    public int Count { get; set; } = 1;

    public int IntervalMs { get; set; } = 80;

    /// <summary>按键文本，如 Ctrl+V / F5 / Enter。</summary>
    public string KeyText { get; set; } = string.Empty;

    /// <summary>等待时长（毫秒）。</summary>
    public int DurationMs { get; set; } = 1000;

    /// <summary>等待时长的随机上限（0 表示不加随机）。</summary>
    public int DurationMaxMs { get; set; }

    /// <summary>Loop 的重复次数。</summary>
    public int Repeat { get; set; } = 2;

    public string Note { get; set; } = string.Empty;

    /// <summary>给列表用的短标签。</summary>
    public string TagText => Kind switch
    {
        StepKind.Click => "点击",
        StepKind.Wait => "等待",
        StepKind.Key => "按键",
        StepKind.Loop => "循环",
        _ => "备注"
    };

    /// <summary>给列表用的一行描述。</summary>
    public string Describe(IEnumerable<ClickPoint>? points = null)
    {
        switch (Kind)
        {
            case StepKind.Click:
                var pt = ResolvePoint(points);
                var name = pt != null ? $"「{pt.Name}」" : string.Empty;
                var xy = pt != null ? $"({pt.X}, {pt.Y})" : $"({X}, {Y})";
                var times = Count > 1 ? $" ×{Count} · 间隔 {IntervalMs}ms" : " ×1";
                return $"点击 {name}{xy} {ButtonText(Button)}{times}";
            case StepKind.Wait:
                return DurationMaxMs > DurationMs
                    ? $"等待 {DurationMs}~{DurationMaxMs} ms（随机）"
                    : $"等待 {DurationMs} ms";
            case StepKind.Key:
                return string.IsNullOrWhiteSpace(KeyText) ? "按键（未设置）" : $"按键 {KeyText}";
            case StepKind.Loop:
                return $"重复 {Math.Max(2, Repeat)} 次（下面连续几步）";
            default:
                return string.IsNullOrWhiteSpace(Note) ? "备注" : Note;
        }
    }

    public ClickPoint? ResolvePoint(IEnumerable<ClickPoint>? points)
    {
        if (string.IsNullOrEmpty(PointId) || points == null) return null;
        foreach (var p in points)
            if (p.Id == PointId) return p;
        return null;
    }

    private static string ButtonText(string? button) => button switch
    {
        "right" => "右键",
        "middle" => "中键",
        "double" => "双击",
        _ => "左键"
    };
}

/// <summary>一条点击脚本。</summary>
public class ClickScript
{
    public string Id { get; set; } = "s" + Guid.NewGuid().ToString("N")[..8];

    public string Name { get; set; } = "新脚本";

    public List<ClickStep> Steps { get; set; } = new();

    /// <summary>整脚本跑几轮。</summary>
    public int LoopCount { get; set; } = 1;

    /// <summary>一直跑，直到手动停止或按 F12。</summary>
    public bool Infinite { get; set; }

    /// <summary>轮与轮之间的间隔（毫秒）。</summary>
    public int RoundDelayMs { get; set; } = 1000;

    /// <summary>点击坐标的随机抖动半径（像素），0 表示不抖。</summary>
    public int JitterPx { get; set; }

    /// <summary>等待时长的随机抖动比例（0–50 %）。</summary>
    public int JitterPercent { get; set; }

    public int Order { get; set; }

    public string Summary => Steps.Count == 0
        ? "空脚本"
        : $"{Steps.Count} 步 · {(Infinite ? "无限循环" : $"循环 {Math.Max(1, LoopCount)} 次")}";
}
