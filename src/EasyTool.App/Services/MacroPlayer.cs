using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EasyTool.Core.Models;
using EasyTool.Core.Storage;

namespace EasyTool.App.Services;

/// <summary>
/// 宏回放：按录制时的时间间隔重放点击与按键，可调速度、可重复、随时可停。
/// </summary>
public sealed class MacroPlayer
{
    private static readonly Lazy<MacroPlayer> Lazy = new(() => new MacroPlayer());
    public static MacroPlayer Instance => Lazy.Value;

    private CancellationTokenSource? _cts;
    private Task? _task;

    public bool IsRunning => _task is { IsCompleted: false };

    /// <summary>回放进度：已执行事件数 / 总数 / 当前第几轮。</summary>
    public event Action<int, int, int>? Progress;

    public event Action<string>? Finished;

    public bool Start(ClickMacro macro, double speed = 1.0, int repeat = 1)
    {
        if (IsRunning || macro.Events.Count == 0) return false;

        var events = new List<MacroEvent>(macro.Events);
        events.Sort((a, b) => a.T.CompareTo(b.T));

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        int rounds = Math.Max(1, repeat);

        _task = Task.Factory.StartNew(() => Run(events, speed, rounds, token), TaskCreationOptions.LongRunning);
        return true;
    }

    public void Stop() => _cts?.Cancel();

    private void Run(List<MacroEvent> events, double speed, int rounds, CancellationToken token)
    {
        if (speed <= 0.05) speed = 1.0;
        string reason = "回放完成";

        try
        {
            for (int round = 1; round <= rounds && !token.IsCancellationRequested; round++)
            {
                int last = 0;
                for (int i = 0; i < events.Count; i++)
                {
                    if (token.IsCancellationRequested) break;

                    var e = events[i];
                    int wait = (int)((e.T - last) / speed);
                    last = e.T;

                    if (wait > 0 && token.WaitHandle.WaitOne(wait)) break;

                    Exec(e);
                    Progress?.Invoke(i + 1, events.Count, round);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("宏回放失败", ex);
            reason = "回放出错：" + ex.Message;
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            Finished?.Invoke(token.IsCancellationRequested ? "已停止" : reason);
        }
    }

    private static void Exec(MacroEvent e)
    {
        switch (e.Kind)
        {
            case "down":
                ClickEffect.Pulse(e.X, e.Y);
                InputSim.MouseDown(e.X, e.Y, e.Button);
                break;
            case "up":
                InputSim.MouseUp(e.X, e.Y, e.Button);
                break;
            case "wheel":
                InputSim.Wheel(e.X, e.Y, e.Delta);
                break;
            case "keydown":
                InputSim.KeyDown(e.Vk);
                break;
            case "keyup":
                InputSim.KeyUp(e.Vk);
                break;
        }
    }
}
