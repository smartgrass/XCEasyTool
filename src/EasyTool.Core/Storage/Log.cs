using System;
using System.IO;

namespace EasyTool.Core.Storage;

/// <summary>极简日志：按天滚动，写 data\logs。</summary>
public static class Log
{
    private static readonly object Gate = new();

    private static string? _dir;

    public static void Init(string logDir) => _dir = logDir;

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            var dir = _dir;
            if (string.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "easytool-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
            var line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}";
            if (ex != null) line += Environment.NewLine + ex;
            lock (Gate)
            {
                File.AppendAllText(file, line + Environment.NewLine);
            }
        }
        catch
        {
            // 日志失败不影响主流程
        }
    }
}
