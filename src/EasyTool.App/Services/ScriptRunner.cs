using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EasyTool.Core.Models;
using EasyTool.Core.Storage;

namespace EasyTool.App.Services;

/// <summary>脚本执行进度（界面状态条用）。</summary>
public readonly struct ScriptProgress
{
    public readonly int StepIndex;
    public readonly int StepTotal;
    public readonly int Round;
    public readonly string StepText;

    public ScriptProgress(int stepIndex, int stepTotal, int round, string stepText)
    {
        StepIndex = stepIndex;
        StepTotal = stepTotal;
        Round = round;
        StepText = stepText;
    }
}

/// <summary>
/// 脚本执行器：按步骤顺序跑，支持循环块、轮循环、坐标抖动与间隔抖动，随时可停。
/// </summary>
public sealed class ScriptRunner
{
    private static readonly Lazy<ScriptRunner> Lazy = new(() => new ScriptRunner());
    public static ScriptRunner Instance => Lazy.Value;

    private CancellationTokenSource? _cts;
    private Task? _task;

    public bool IsRunning => _task is { IsCompleted: false };

    /// <summary>每跑一步都发一次（在后台线程，界面自己切 UI 线程）。</summary>
    public event Action<ScriptProgress>? Progress;

    /// <summary>结束（正常跑完或被停止）。</summary>
    public event Action<string>? Finished;

    private const int MaxNesting = 5;

    public bool Start(ClickScript script, IEnumerable<ClickPoint> points)
    {
        if (IsRunning) return false;
        if (script.Steps.Count == 0) return false;

        var list = new List<ClickPoint>(points);
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _task = Task.Factory.StartNew(() => Run(script, list, token), TaskCreationOptions.LongRunning);
        return true;
    }

    public void Stop() => _cts?.Cancel();

    private void Run(ClickScript script, List<ClickPoint> points, CancellationToken token)
    {
        var steps = script.Steps;
        int total = steps.Count;
        string reason = "跑完了";

        try
        {
            int round = 0;
            while (!token.IsCancellationRequested)
            {
                round++;
                if (!script.Infinite && round > Math.Max(1, script.LoopCount)) break;

                ExecRange(script, steps, 0, steps.Count, points, token, 0, round, total);

                if (token.IsCancellationRequested) break;
                if (!script.Infinite && round >= Math.Max(1, script.LoopCount)) break;

                if (script.RoundDelayMs > 0 && token.WaitHandle.WaitOne(script.RoundDelayMs)) break;
            }
        }
        catch (Exception ex)
        {
            Log.Warn("脚本执行失败", ex);
            reason = "执行出错：" + ex.Message;
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            Finished?.Invoke(token.IsCancellationRequested ? "已停止" : reason);
        }
    }

    private void ExecRange(ClickScript script, List<ClickStep> steps, int start, int end,
        List<ClickPoint> points, CancellationToken token, int depth, int round, int total)
    {
        int i = start;
        while (i < end)
        {
            if (token.IsCancellationRequested) return;

            var step = steps[i];

            if (step.Kind == StepKind.Loop)
            {
                int blockEnd = FindBlockEnd(steps, i, end);
                int times = Math.Clamp(step.Repeat, 2, 9999);

                if (depth < MaxNesting)
                {
                    for (int k = 0; k < times && !token.IsCancellationRequested; k++)
                    {
                        ExecRange(script, steps, i + 1, blockEnd, points, token, depth + 1, round, total);
                    }
                }

                i = blockEnd;
                continue;
            }

            Progress?.Invoke(new ScriptProgress(i, total, round, step.Describe(points)));
            Exec(script, step, points, token);
            i++;
        }
    }

    /// <summary>循环块到哪结束：下一个 Loop 或区间末尾。</summary>
    private static int FindBlockEnd(List<ClickStep> steps, int loopIndex, int end)
    {
        for (int j = loopIndex + 1; j < end; j++)
        {
            if (steps[j].Kind == StepKind.Loop) return j;
        }

        return end;
    }

    private void Exec(ClickScript script, ClickStep step, List<ClickPoint> points, CancellationToken token)
    {
        switch (step.Kind)
        {
            case StepKind.Click:
            {
                var point = step.ResolvePoint(points);
                int x = point?.X ?? step.X;
                int y = point?.Y ?? step.Y;
                string button = point?.Button ?? step.Button;
                int count = point?.Count ?? Math.Max(1, step.Count);
                int interval = point?.IntervalMs ?? Math.Max(20, step.IntervalMs);

                if (script.JitterPx > 0)
                {
                    x += Random.Shared.Next(-script.JitterPx, script.JitterPx + 1);
                    y += Random.Shared.Next(-script.JitterPx, script.JitterPx + 1);
                }

                InputSim.Click(x, y, button, count, interval);
                break;
            }

            case StepKind.Wait:
            {
                int ms = step.DurationMs;
                if (step.DurationMaxMs > step.DurationMs)
                {
                    ms = Random.Shared.Next(Math.Max(0, step.DurationMs), step.DurationMaxMs);
                }

                if (script.JitterPercent > 0)
                {
                    int spread = (int)(ms * Math.Clamp(script.JitterPercent, 0, 50) / 100.0);
                    ms += Random.Shared.Next(-spread, spread + 1);
                }

                Wait(ms, token);
                break;
            }

            case StepKind.Key:
                InputSim.SendKeyText(step.KeyText);
                Wait(Math.Max(20, step.IntervalMs), token);
                break;
        }
    }

    private static void Wait(int ms, CancellationToken token)
    {
        if (ms <= 0) return;
        token.WaitHandle.WaitOne(Math.Min(ms, 24 * 60 * 60 * 1000));
    }
}
