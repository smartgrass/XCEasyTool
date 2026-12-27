using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;
using EasyTool.Core.Models;

namespace EasyTool.Core.Storage;

/// <summary>data\ 目录下的持久化存储（便携模式）。</summary>
public sealed class DataStore
{
    private static readonly string[] WallpaperExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".webp" };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public string Root { get; }

    public string ImagesDir => Path.Combine(Root, "images");

    public string LogsDir => Path.Combine(Root, "logs");

    private string DbPath => Path.Combine(Root, "db.json");

    public AppSettings Settings { get; private set; } = new();

    public List<EntryGroup> Groups { get; private set; } = new();

    public List<Entry> Entries { get; private set; } = new();

    /// <summary>快速启动的快捷方式，数组顺序即界面顺序。</summary>
    public List<QuickItem> Quick { get; private set; } = new();

    /// <summary>快速启动自己的分组（与剪切板分组互不影响）。</summary>
    public List<EntryGroup> QuickGroups { get; private set; } = new();

    /// <summary>模拟点击的点键，数组顺序即展示顺序。</summary>
    public List<ClickPoint> ClickPoints { get; private set; } = new();

    /// <summary>模拟点击的点键分组（只有当前分组的点键生效）。</summary>
    public List<EntryGroup> ClickGroups { get; private set; } = new();

    /// <summary>模拟点击的脚本。</summary>
    public List<ClickScript> ClickScripts { get; private set; } = new();

    /// <summary>模拟点击录好的宏。</summary>
    public List<ClickMacro> ClickMacros { get; private set; } = new();

    /// <summary>截图页的临时预览（数组顺序新→旧）。</summary>
    public List<ShotCacheItem> ShotCache { get; private set; } = new();

    public DataStore(string? root = null)
    {
        Root = root ?? Path.Combine(AppContext.BaseDirectory, "data");
    }

    // ---------------------------------------------------------------- 载入 / 保存

    public void Load()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(ImagesDir);
        Directory.CreateDirectory(LogsDir);

        DbFile? db = null;
        if (File.Exists(DbPath))
        {
            try
            {
                db = JsonSerializer.Deserialize<DbFile>(File.ReadAllText(DbPath), JsonOptions);
            }
            catch (Exception ex)
            {
                Log.Warn("db.json 解析失败，已备份", ex);
                try { File.Copy(DbPath, DbPath + ".bad", true); } catch { /* 忽略 */ }
            }
        }

        db ??= new DbFile();
        Settings = db.Settings ?? new AppSettings();
        Groups = db.Groups is { Count: > 0 } ? db.Groups : new List<EntryGroup>();
        Entries = db.Entries ?? new List<Entry>();
        Quick = (db.Quick ?? new List<QuickItem>()).OrderBy(q => q.Order).ToList();
        NormalizeQuickOrder();

        QuickGroups = db.QuickGroups is { Count: > 0 } ? db.QuickGroups : new List<EntryGroup>();
        if (!QuickGroups.Any(g => g.Id == QuickGroupDefaults.DefaultId))
        {
            QuickGroups.Insert(0, new EntryGroup(QuickGroupDefaults.DefaultId, "默认", 0));
        }

        QuickGroups = QuickGroups.OrderBy(g => g.Order).ToList();

        // 老数据没有分组，归到默认组
        foreach (var item in Quick)
        {
            if (string.IsNullOrEmpty(item.GroupId)) item.GroupId = QuickGroupDefaults.DefaultId;
        }

        ClickGroups = db.ClickGroups is { Count: > 0 } ? db.ClickGroups : new List<EntryGroup>();
        if (!ClickGroups.Any(g => g.Id == ClickGroupDefaults.DefaultId))
        {
            ClickGroups.Insert(0, new EntryGroup(ClickGroupDefaults.DefaultId, "默认", 0));
        }

        ClickGroups = ClickGroups.OrderBy(g => g.Order).ToList();

        ClickPoints = (db.ClickPoints ?? new List<ClickPoint>()).OrderBy(c => c.Order).ToList();

        // 老数据没有分组，归到默认组
        foreach (var point in ClickPoints)
        {
            if (string.IsNullOrEmpty(point.GroupId)) point.GroupId = ClickGroupDefaults.DefaultId;
        }

        // 分组被手工删掉时，点键回到默认组，免得看不见
        foreach (var point in ClickPoints)
        {
            if (!ClickGroups.Any(g => g.Id == point.GroupId)) point.GroupId = ClickGroupDefaults.DefaultId;
        }

        NormalizeClickOrder();

        ClickScripts = (db.ClickScripts ?? new List<ClickScript>()).OrderBy(c => c.Order).ToList();
        foreach (var script in ClickScripts)
        {
            script.Steps ??= new List<ClickStep>();
            NormalizeScriptOrder();
        }

        ClickMacros = (db.ClickMacros ?? new List<ClickMacro>()).OrderBy(c => c.Order).ToList();
        foreach (var macro in ClickMacros) macro.Events ??= new List<MacroEvent>();

        ShotCache = (db.ShotCache ?? new List<ShotCacheItem>())
            .OrderByDescending(s => s.CreatedAt)
            .ToList();

        if (!Groups.Any(g => g.Id == EntryGroup.DefaultId))
        {
            Groups.Insert(0, new EntryGroup(EntryGroup.DefaultId, "默认", 0));
        }

        Groups = Groups.OrderBy(g => g.Order).ToList();
    }

    public void Save()
    {
        try
        {
            var db = new DbFile
            {
                Settings = Settings,
                Groups = Groups,
                Entries = Entries,
                Quick = Quick,
                QuickGroups = QuickGroups,
                ClickPoints = ClickPoints,
                ClickGroups = ClickGroups,
                ClickScripts = ClickScripts,
                ClickMacros = ClickMacros,
                ShotCache = ShotCache
            };
            var json = JsonSerializer.Serialize(db, JsonOptions);
            var tmp = DbPath + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(DbPath))
            {
                File.Replace(tmp, DbPath, null);
            }
            else
            {
                File.Move(tmp, DbPath);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("db.json 写入失败", ex);
        }
    }

    // ---------------------------------------------------------------- 条目

    /// <summary>某个分组的条目，按 db.json 里的数组顺序（= 界面展示顺序）。</summary>
    public IEnumerable<Entry> EntriesOf(string groupId) =>
        Entries.Where(e => e.GroupId == groupId);

    public int CountOf(string groupId) => Entries.Count(e => e.GroupId == groupId);

    public void AddEntry(Entry entry)
    {
        Entries.Insert(0, entry);
        TrimToLimit();
    }

    /// <summary>按界面顺序写回某个分组的条目，只占用该组原本的槽位，不影响其它分组。</summary>
    public void ApplyGroupOrder(string groupId, IList<Entry> ordered)
    {
        var queue = ordered.Where(e => e.GroupId == groupId).ToList();
        var slot = 0;
        for (int i = 0; i < Entries.Count && slot < queue.Count; i++)
        {
            if (Entries[i].GroupId != groupId) continue;
            Entries[i] = queue[slot++];
        }
    }

    public void RemoveEntry(Entry entry)
    {
        Entries.Remove(entry);
        DeleteEntryFile(entry);
    }

    /// <summary>清空某个分组（连同图片文件）。</summary>
    public void ClearGroup(string groupId)
    {
        foreach (var entry in Entries.Where(e => e.GroupId == groupId).ToList())
        {
            Entries.Remove(entry);
            DeleteEntryFile(entry);
        }
    }

    public void MoveEntry(Entry entry, string groupId) => entry.GroupId = groupId;

    private void TrimToLimit()
    {
        var limit = Math.Max(10, Settings.EntryLimit);
        while (Entries.Count > limit)
        {
            var oldest = Entries.OrderBy(e => e.CreatedAt).FirstOrDefault(e => !e.Pinned);
            if (oldest == null) break;
            RemoveEntry(oldest);
        }
    }

    public string? AbsolutePath(Entry entry)
    {
        if (string.IsNullOrEmpty(entry.FilePath)) return null;
        var full = Path.Combine(Root, entry.FilePath);
        return File.Exists(full) ? full : null;
    }

    private void DeleteEntryFile(Entry entry)
    {
        try
        {
            var full = AbsolutePath(entry);
            if (full != null) File.Delete(full);
        }
        catch (Exception ex)
        {
            Log.Warn("删除条目文件失败", ex);
        }
    }

    // ---------------------------------------------------------------- 快速启动

    /// <summary>某个分组下的快捷方式（列表顺序即界面顺序）。</summary>
    public List<QuickItem> QuickItemsOf(string groupId) =>
        Quick.Where(q => q.GroupId == groupId).ToList();

    public int QuickCountOf(string groupId) => Quick.Count(q => q.GroupId == groupId);

    /// <summary>加一个快捷方式到指定分组；同一分组里同一个路径已存在则返回 null。</summary>
    public QuickItem? AddQuick(string path, string groupId = QuickGroupDefaults.DefaultId)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        var existing = Quick.FirstOrDefault(q =>
            q.GroupId == groupId && string.Equals(q.Path, path, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return null;

        var item = new QuickItem
        {
            Path = path,
            GroupId = groupId,
            Order = Quick.Count == 0 ? 0 : Quick.Max(q => q.Order) + 1
        };
        Quick.Add(item);
        return item;
    }

    public void RemoveQuick(QuickItem item)
    {
        Quick.Remove(item);
        NormalizeQuickOrder();
    }

    /// <summary>把某一组按拖动后的顺序重排（不丢其它组的项）。</summary>
    public void ApplyQuickOrder(string groupId, IList<QuickItem> ordered)
    {
        var queue = ordered.Where(q => q.GroupId == groupId).ToList();
        int slot = 0;
        for (int i = 0; i < Quick.Count && slot < queue.Count; i++)
        {
            if (Quick[i].GroupId != groupId) continue;
            Quick[i] = queue[slot++];
        }
        NormalizeQuickOrder();
    }

    /// <summary>把一个快捷方式移到别的分组，排在目标组末尾。</summary>
    public void MoveQuick(QuickItem item, string groupId)
    {
        if (item.GroupId == groupId) return;
        Quick.Remove(item);
        item.GroupId = groupId;
        Quick.Add(item);
        NormalizeQuickOrder();
    }

    /// <summary>列表顺序就是展示顺序，Order 只跟着位置重排成 0..n-1。</summary>
    public void NormalizeQuickOrder()
    {
        for (int i = 0; i < Quick.Count; i++) Quick[i].Order = i;
    }

    // ---------------------------------------------------------------- 快速启动分组

    public EntryGroup GetQuickGroup(string id) =>
        QuickGroups.FirstOrDefault(g => g.Id == id) ?? QuickGroups[0];

    public EntryGroup AddQuickGroup(string name)
    {
        var group = new EntryGroup("qg" + Guid.NewGuid().ToString("N")[..8], name, QuickGroups.Count);
        QuickGroups.Add(group);
        return group;
    }

    public void RenameQuickGroup(EntryGroup group, string name) => group.Name = name;

    /// <summary>删除快速启动分组：内容并入「默认」。默认分组不可删。</summary>
    public void DeleteQuickGroup(EntryGroup group)
    {
        if (group.Id == QuickGroupDefaults.DefaultId) return;
        foreach (var item in Quick.Where(q => q.GroupId == group.Id)) item.GroupId = QuickGroupDefaults.DefaultId;
        QuickGroups.Remove(group);
    }

    // ---------------------------------------------------------------- 模拟点击

    /// <summary>全部点键（列表顺序即展示顺序）。</summary>
    public List<ClickPoint> ClickPointsList() => ClickPoints.ToList();

    /// <summary>某个分组里的点键（顺序即展示顺序）。</summary>
    public List<ClickPoint> ClickPointsOf(string groupId) =>
        ClickPoints.Where(p => p.GroupId == groupId).ToList();

    public int ClickCountOf(string groupId) => ClickPoints.Count(p => p.GroupId == groupId);

    public ClickPoint AddClickPoint(string groupId = ClickGroupDefaults.DefaultId)
    {
        var point = new ClickPoint { GroupId = groupId, Order = ClickPoints.Count };
        ClickPoints.Add(point);
        return point;
    }

    public void RemoveClickPoint(ClickPoint point)
    {
        ClickPoints.Remove(point);
        NormalizeClickOrder();
    }

    /// <summary>按拖动后的顺序重排某一组（只占该组原本的槽位，不影响其它组）。</summary>
    public void ApplyClickOrder(string groupId, IList<ClickPoint> ordered)
    {
        var queue = ordered.Where(p => p.GroupId == groupId).ToList();
        int slot = 0;
        for (int i = 0; i < ClickPoints.Count && slot < queue.Count; i++)
        {
            if (ClickPoints[i].GroupId != groupId) continue;
            ClickPoints[i] = queue[slot++];
        }

        NormalizeClickOrder();
    }

    public void NormalizeClickOrder()
    {
        for (int i = 0; i < ClickPoints.Count; i++) ClickPoints[i].Order = i;
    }

    /// <summary>同一分组里，同一个触发键是否已经被别的点键占用（不同分组可以重名）。</summary>
    public ClickPoint? FindByKey(string key, string groupId, string? exceptId = null) =>
        ClickPoints.FirstOrDefault(p =>
            p.GroupId == groupId &&
            p.Id != exceptId &&
            string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------- 模拟点击分组

    public EntryGroup GetClickGroup(string id) =>
        ClickGroups.FirstOrDefault(g => g.Id == id) ?? ClickGroups[0];

    public EntryGroup AddClickGroup(string name)
    {
        var group = new EntryGroup("cg" + Guid.NewGuid().ToString("N")[..8], name, ClickGroups.Count);
        ClickGroups.Add(group);
        return group;
    }

    public void RenameClickGroup(EntryGroup group, string name) => group.Name = name;

    /// <summary>删除点键分组：组里的点键一起删掉。默认分组不可删。</summary>
    public int DeleteClickGroup(EntryGroup group)
    {
        if (group.Id == ClickGroupDefaults.DefaultId) return 0;

        var removed = ClickPoints.Where(p => p.GroupId == group.Id).ToList();
        foreach (var point in removed) ClickPoints.Remove(point);

        ClickGroups.Remove(group);
        NormalizeClickOrder();
        return removed.Count;
    }

    /// <summary>把点键挪到别的分组，排在目标组末尾。</summary>
    public void MoveClickPoint(ClickPoint point, string groupId)
    {
        if (point.GroupId == groupId) return;
        ClickPoints.Remove(point);
        point.GroupId = groupId;
        ClickPoints.Add(point);
        NormalizeClickOrder();
    }

    // ---------------------------------------------------------------- 模拟点击：脚本与宏

    /// <summary>全部脚本（列表顺序即展示顺序）。</summary>
    public List<ClickScript> ClickScriptsList() => ClickScripts.ToList();

    public ClickScript AddClickScript(string name = "新脚本")
    {
        var script = new ClickScript { Name = name, Order = ClickScripts.Count };
        ClickScripts.Add(script);
        return script;
    }

    public void RemoveClickScript(ClickScript script)
    {
        ClickScripts.Remove(script);
        NormalizeScriptOrder();
    }

    public void NormalizeScriptOrder()
    {
        for (int i = 0; i < ClickScripts.Count; i++) ClickScripts[i].Order = i;
    }

    /// <summary>全部宏（新录的排最前）。</summary>
    public List<ClickMacro> ClickMacrosList() => ClickMacros.ToList();

    public ClickMacro AddClickMacro(ClickMacro macro)
    {
        macro.Order = 0;
        ClickMacros.Insert(0, macro);
        for (int i = 0; i < ClickMacros.Count; i++) ClickMacros[i].Order = i;
        return macro;
    }

    public void RemoveClickMacro(ClickMacro macro)
    {
        ClickMacros.Remove(macro);
        for (int i = 0; i < ClickMacros.Count; i++) ClickMacros[i].Order = i;
    }

    // ---------------------------------------------------------------- 截图临时预览

    /// <summary>每张临时截图至少保留这么久（自然日到点后还要满足它才清）。</summary>
    public const int ShotMinimumKeepHours = 3;

    /// <summary>临时预览列表（新→旧）。</summary>
    public List<ShotCacheItem> ShotCacheList() => ShotCache.ToList();

    public ShotCacheItem AddShot(ShotCacheItem item)
    {
        ShotCache.Insert(0, item);
        return item;
    }

    /// <summary>从临时预览删掉一条；没存档的那份 PNG 一并删掉。</summary>
    public void RemoveShot(ShotCacheItem item)
    {
        ShotCache.Remove(item);
        DeleteShotFile(item);
    }

    /// <summary>清空临时预览（存档过的文件留给「图片」页）。</summary>
    public void ClearShotCache()
    {
        foreach (var item in ShotCache)
        {
            if (!item.Archived) DeleteShotFile(item);
        }
        ShotCache.Clear();
    }

    /// <summary>到期的临时截图：自然日差 ≥ 存活天数，并且这张已经满 3 小时。</summary>
    public static bool IsShotExpired(ShotCacheItem item, DateTimeOffset now, int days)
    {
        var keepDays = Math.Max(1, days);
        var dayGap = (now.LocalDateTime.Date - item.CreatedAt.LocalDateTime.Date).Days;
        if (dayGap < keepDays) return false;
        return now - item.CreatedAt >= TimeSpan.FromHours(ShotMinimumKeepHours);
    }

    /// <summary>按条数与存活时间清理临时预览，返回删掉的条数。</summary>
    public int PruneShotCache(DateTimeOffset now, int capacity, int days)
    {
        var removed = 0;

        foreach (var item in ShotCache.ToList())
        {
            if (!IsShotExpired(item, now, days)) continue;
            ShotCache.Remove(item);
            DeleteShotFile(item);
            removed++;
        }

        capacity = Math.Clamp(capacity, 1, 10);
        while (ShotCache.Count > capacity)
        {
            var last = ShotCache[^1];
            ShotCache.RemoveAt(ShotCache.Count - 1);
            DeleteShotFile(last);
            removed++;
        }

        return removed;
    }

    public string? AbsoluteShotPath(ShotCacheItem item)
    {
        if (string.IsNullOrEmpty(item.FilePath)) return null;
        var full = Path.Combine(Root, item.FilePath);
        return File.Exists(full) ? full : null;
    }

    private void DeleteShotFile(ShotCacheItem item)
    {
        if (item.Archived) return; // 文件还给「图片」页的存档用
        try
        {
            var full = AbsoluteShotPath(item);
            if (full != null) File.Delete(full);
        }
        catch (Exception ex)
        {
            Log.Warn("删除临时截图文件失败", ex);
        }
    }

    // ---------------------------------------------------------------- 分组

    public EntryGroup GetGroup(string id) =>
        Groups.FirstOrDefault(g => g.Id == id) ?? Groups[0];

    public EntryGroup AddGroup(string name)
    {
        var group = new EntryGroup("g" + Guid.NewGuid().ToString("N")[..8], name, Groups.Count);
        Groups.Add(group);
        return group;
    }

    public void RenameGroup(EntryGroup group, string name) => group.Name = name;

    /// <summary>删除分组：内容并入「默认」。默认分组不可删。</summary>
    public void DeleteGroup(EntryGroup group)
    {
        if (group.Id == EntryGroup.DefaultId) return;
        foreach (var entry in Entries.Where(e => e.GroupId == group.Id))
        {
            entry.GroupId = EntryGroup.DefaultId;
        }
        Groups.Remove(group);
    }

    // ---------------------------------------------------------------- 图片

    /// <summary>把位图存成 PNG，返回相对 data 目录的路径。</summary>
    public string SaveImage(BitmapSource source)
    {
        var folder = Path.Combine(ImagesDir, DateTime.Now.ToString("yyyyMM"));
        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N") + ".png";
        var full = Path.Combine(folder, name);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using (var stream = File.Create(full))
        {
            encoder.Save(stream);
        }

        return Path.GetRelativePath(Root, full);
    }

    // ---------------------------------------------------------------- 壁纸

    /// <summary>从壁纸文件夹随机取一张并缓存到 data 目录；没有可用图返回 null。</summary>
    public string? PickWallpaper()
    {
        var dir = Settings.WallpaperDir;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;

        var candidates = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir))
            {
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (!WallpaperExtensions.Contains(ext)) continue;
                var info = new FileInfo(file);
                if (info.Length > 20L * 1024 * 1024) continue;
                candidates.Add(file);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("枚举壁纸目录失败", ex);
            return null;
        }

        if (candidates.Count == 0) return null;

        var pick = candidates[Random.Shared.Next(candidates.Count)];
        try
        {
            var ext = Path.GetExtension(pick);
            var cache = Path.Combine(Root, "wallpaper_cache" + ext);
            foreach (var old in Directory.EnumerateFiles(Root, "wallpaper_cache.*"))
            {
                if (!string.Equals(old, cache, StringComparison.OrdinalIgnoreCase)) File.Delete(old);
            }
            File.Copy(pick, cache, true);
            return cache;
        }
        catch (Exception ex)
        {
            Log.Warn("缓存壁纸失败", ex);
            return null;
        }
    }

    private sealed class DbFile
    {
        public AppSettings? Settings { get; set; }

        public List<EntryGroup>? Groups { get; set; }

        public List<Entry>? Entries { get; set; }

        public List<QuickItem>? Quick { get; set; }

        public List<EntryGroup>? QuickGroups { get; set; }

        public List<ClickPoint>? ClickPoints { get; set; }

        public List<EntryGroup>? ClickGroups { get; set; }

        public List<ClickScript>? ClickScripts { get; set; }

        public List<ClickMacro>? ClickMacros { get; set; }

        public List<ShotCacheItem>? ShotCache { get; set; }
    }
}
