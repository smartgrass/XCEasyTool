using System;
using System.Threading;
using System.Windows;
using EasyTool.App.Services;
using EasyTool.App.Tray;
using EasyTool.Core.Apps;
using EasyTool.Core.Storage;

namespace EasyTool.App;

public partial class App : Application
{
    private const string MutexName = @"Local\EasyTool.Instance.v1";
    private const string EventName = @"Local\EasyTool.Activate.v1";

    private Mutex? _mutex;
    private EventWaitHandle? _wake;
    private Thread? _wakeThread;
    private DataStore? _data;
    private MainWindow? _window;
    private TrayIcon? _tray;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, MutexName, out var created);
        if (!created)
        {
            // 已有实例在跑：唤起它然后自己退出
            try { EventWaitHandle.OpenExisting(EventName).Set(); } catch { /* 忽略 */ }
            Shutdown();
            return;
        }

        _wake = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        _wakeThread = new Thread(WakeLoop) { IsBackground = true, Name = "EasyTool.Wake" };
        _wakeThread.Start();

        _data = new DataStore();
        _data.Load();
        Log.Init(_data.LogsDir);
        Log.Info("EasyTool 启动，数据目录 " + _data.Root);

        // 截图临时预览：启动时先清一遍过期记录（隔天消失，但每张至少留 3 小时）
        try
        {
            var removed = _data.PruneShotCache(DateTimeOffset.Now,
                _data.Settings.ShotCacheCapacity, _data.Settings.ShotCacheDays);
            if (removed > 0) _data.Save();
        }
        catch (Exception ex)
        {
            Log.Warn("启动清理临时截图失败", ex);
        }

        // 先把主题配色写进 Application.Resources，窗口创建时就是正确颜色
        Theme.Apply(_data.Settings);

        var registry = new AppRegistry(AppCatalog.Create());
        global::EasyTool.App.MainWindow.StartPageOverride = ReadStartPageOverride(e.Args);        _window = new MainWindow(_data, registry);

        // 模拟点击的触发键常驻：不依赖是否进过那个页面
        InstallClickerHooks();
        _window.ExitRequested += (_, _) => ExitApp();
        _window.HiddenToTray += (_, _) => _tray?.ShowHintOnce();

        _tray = new TrayIcon(ShowWindow, ExitApp);
        _tray.UpdateTip(_data.Root);

        ShowWindow();
    }

    // 调试用：EasyTool.exe --page=settings / --page=core.clipboard 直接打开指定页
    private static string? ReadStartPageOverride(string[] args)    {
        foreach (var arg in args)
        {
            const string prefix = "--page=";
            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && arg.Length > prefix.Length)
                return arg.Substring(prefix.Length).Trim();
        }
        return null;
    }

    /// <summary>装上全局键鼠钩子，并按已存的点键刷新绑定。</summary>
    private void InstallClickerHooks()
    {
        if (_data == null) return;

        try
        {
            var hooks = InputHooks.Instance;
            hooks.Install();
            var s = _data.Settings;
            var groupId = _data.ClickGroups.Exists(g => g.Id == s.ClickerGroupId)
                ? s.ClickerGroupId
                : Core.Models.ClickGroupDefaults.DefaultId;
            hooks.Refresh(_data.ClickPointsOf(groupId), s.ClickerEnabled, s.ClickerRestoreCursor, s.ClickerDelayMs,
                s.ClickerStopKey, s.ClickerAllowSingleKey, s.ClickerShowClickEffect);
        }
        catch (Exception ex)
        {
            Log.Warn("安装模拟点击热键失败", ex);
        }
    }

    private void WakeLoop()    {
        try
        {
            while (true)
            {
                _wake?.WaitOne();
                Dispatcher.BeginInvoke(new Action(ShowWindow));
            }
        }
        catch
        {
            // 退出时句柄释放，结束线程
        }
    }

    /// <summary>
    /// 放开单实例锁：提权重启前先调一次，否则新进程会以为自己重复启动而退出。
    /// </summary>
    public void ReleaseInstanceLock()
    {
        try
        {
            _mutex?.ReleaseMutex();
        }
        catch
        {
            // 不是持有者时释放会抛，忽略
        }

        try { _mutex?.Dispose(); } catch { /* 忽略 */ }
        try { _wake?.Dispose(); } catch { /* 忽略 */ }

        _mutex = null;
        _wake = null;
    }

    private void ShowWindow()
    {
        if (_window == null || _window.IsClosed) return;

        try
        {
            // 从托盘/最小化回来算"重新打开"：换一张壁纸（需求 2.2）
            bool reopening = !_window.IsVisible || _window.WindowState == WindowState.Minimized;

            if (!_window.IsVisible)
            {
                _window.Show();
            }
            else if (_window.WindowState == WindowState.Minimized)
            {
                _window.WindowState = WindowState.Normal;
            }

            _window.Activate();
            _window.Focus();

            if (reopening) _window.RefreshWallpaperSilently();
        }
        catch (Exception ex)
        {
            Log.Warn("显示窗口失败", ex);
        }
    }

    private void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;

        try
        {
            _window?.PersistState();
            _data?.Save();
        }
        catch (Exception ex)
        {
            Log.Warn("退出前保存失败", ex);
        }

        _tray?.Dispose();
        try { _window?.CloseForExit(); } catch { /* 忽略 */ }

        try { _wake?.Set(); } catch { /* 忽略 */ }

        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exiting = true;
        try { InputHooks.Instance.Dispose(); } catch { /* 忽略 */ }
        _tray?.Dispose();
        try { _wake?.Dispose(); } catch { /* 忽略 */ }
        try { _mutex?.ReleaseMutex(); } catch { /* 忽略 */ }
        try { _mutex?.Dispose(); } catch { /* 忽略 */ }
        base.OnExit(e);
    }
}
