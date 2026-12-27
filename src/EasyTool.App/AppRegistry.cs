using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using EasyTool.App.Apps;
using EasyTool.Core.Apps;

namespace EasyTool.App;

/// <summary>内置应用登记表。</summary>
public sealed class AppRegistry
{
    private readonly List<IApp> _apps;

    public AppRegistry(IEnumerable<IApp> apps)
    {
        _apps = apps.OrderBy(a => a.Order).ToList();
    }

    public IReadOnlyList<IApp> Apps => _apps;

    public IApp? Find(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        return _apps.FirstOrDefault(a => a.Id == id);
    }
}

public static class AppCatalog
{
    // 「图片」应用暂时下线：截图改在截图页的临时预览里看，ImageApp / ImageView 保留，接回来时把这一行取消注释即可。
    public static IReadOnlyList<IApp> Create() => new List<IApp>
    {
        new ClipboardApp(),
        new QuickLaunchApp(),
        new ClickerApp(),
        new ScreenshotApp(),
        // new ImageApp(),
        new TranslateApp(),
        new AppsApp()
    };
}
