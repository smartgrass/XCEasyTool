using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace EasyTool.App.Tray;

/// <summary>托盘图标：左键/双击打开主界面，右键菜单退出。</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _notify;
    private readonly Icon _icon;
    private bool _hinted;
    private bool _disposed;

    public TrayIcon(Action open, Action exit)
    {
        _icon = CreateIcon();

        var menu = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("打开 EasyTool");
        openItem.Click += (_, _) => open();
        var exitItem = new ToolStripMenuItem("退出 EasyTool");
        exitItem.Click += (_, _) => exit();
        menu.Items.Add(openItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notify = new NotifyIcon
        {
            Icon = _icon,
            Text = "EasyTool",
            Visible = true,
            ContextMenuStrip = menu
        };
        _notify.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) open();
        };
        _notify.DoubleClick += (_, _) => open();
    }

    public void UpdateTip(string dataRoot)
    {
        if (_notify == null) return;
        var tip = "EasyTool · 数据：" + dataRoot;
        if (tip.Length > 63) tip = tip.Substring(0, 60) + "...";
        _notify.Text = tip;
    }

    public void ShowHintOnce()
    {
        if (_hinted || _notify == null) return;
        _hinted = true;
        try
        {
            _notify.BalloonTipTitle = "EasyTool 仍在后台";
            _notify.BalloonTipText = "已最小化到托盘，点击托盘图标可重新打开。";
            _notify.ShowBalloonTip(2500);
        }
        catch
        {
            // 气泡提示失败不影响使用
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_notify != null)
            {
                _notify.Visible = false;
                _notify.ContextMenuStrip?.Dispose();
                _notify.Dispose();
            }
        }
        catch { /* 忽略 */ }
        _icon?.Dispose();
    }

    // ------------------------------------------------------------------ 图标绘制

    private static Icon CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            using var path = RoundedRect(new Rectangle(1, 1, 30, 30), 8);
            using var brush = new LinearGradientBrush(
                new Point(1, 1), new Point(31, 31),
                Color.FromArgb(43, 108, 246), Color.FromArgb(110, 168, 255));
            g.FillPath(brush, path);

            using var font = new Font("Segoe UI", 19, FontStyle.Bold, GraphicsUnit.Pixel);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString("E", font, Brushes.White, new RectangleF(0, 1, 32, 31), format);
        }

        var handle = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private static GraphicsPath RoundedRect(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
