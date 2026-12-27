using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EasyTool.App.Services;
using EasyTool.Core.Apps;
using EasyTool.Core.Models;

namespace EasyTool.App.Views;

public partial class ClipboardView : UserControl
{
    private const int ClickDelayMs = 220;
    private const double DragThreshold = 6;

    private readonly IAppContext _context;
    private readonly ObservableCollection<EntryRow> _rows = new();
    private readonly HashSet<string> _selected = new();

    private string _groupId = ClipboardState.Instance.GroupId;
    private bool _editMode;

    private DispatcherTimer? _clickTimer;
    private EntryRow? _pendingClickRow;

    private EntryRow? _pressRow;
    private Point _pressPoint;
    private bool _dragging;
    private int _dropIndex = -1;


    public ClipboardView(IAppContext context)
    {
        InitializeComponent();

        _context = context;
        EntryList.ItemsSource = _rows;
        EntryList.ContextMenu = BuildPasteMenu();

        ClipboardState.Instance.GroupChanged += OnGroupChanged;
        Unloaded += (_, _) =>
        {
            ClipboardState.Instance.GroupChanged -= OnGroupChanged;
            CancelPendingClick();
            _pendingClickRow = null;
            ExitEditMode();
            CloseGroupEditor();
        };

        BuildChips();
        Reload();
    }

    /// <summary>切换分组：先退出编辑态，再重画。</summary>
    private void OnGroupChanged()
    {
        ExitEditMode();
        _groupId = ClipboardState.Instance.GroupId;
        BuildChips();
        Reload();
    }

    // ---------------------------------------------------------------- 分组

    private void BuildChips()
    {
        var groups = _context.Data.Groups;
        if (!groups.Exists(g => g.Id == _groupId)) _groupId = EntryGroup.DefaultId;

        ChipHost.Children.Clear();
        foreach (var group in groups)
        {
            int count = _context.Data.CountOf(group.Id);
            bool selected = group.Id == _groupId;

            var name = new TextBlock
            {
                Text = group.Name,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
            var badge = new TextBlock
            {
                Text = count > 0 ? count.ToString() : string.Empty,
                FontSize = 9.5,
                Margin = new Thickness(4, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(name);
            content.Children.Add(badge);

            var chip = new Button
            {
                Style = (Style)FindResource("ChipButton"),
                Content = content,
                Tag = group
            };

            if (selected)
            {
                chip.Background = (Brush)FindResource("PrimaryWeakBrush");
                chip.BorderBrush = Theme.Res("PrimaryBrush");
                System.Windows.Documents.TextElement.SetForeground(content, (Brush)FindResource("PrimaryBrush"));
                name.FontWeight = FontWeights.Bold;
                badge.Foreground = Theme.Res("PrimaryBrush");
            }
            else
            {
                System.Windows.Documents.TextElement.SetForeground(content, Theme.Res("SubTextBrush"));
                badge.Foreground = Theme.Res("SubTextBrush");
            }

            chip.Click += (s, _) =>
            {
                var g = (EntryGroup)((Button)s).Tag;
                ClipboardState.Instance.SetGroup(g.Id);
            };

            chip.ContextMenu = BuildGroupMenu(group);
            ChipHost.Children.Add(chip);
        }

        var add = new Button
        {
            Style = (Style)FindResource("ChipButton"),
            Content = "＋ 新建分组",
            Foreground = Theme.Res("SubTextBrush"),
            BorderBrush = Theme.Res("InputBorderBrush")
        };
        add.Click += (_, _) => OpenGroupEditor(null);
        ChipHost.Children.Add(add);
    }

    private ContextMenu BuildGroupMenu(EntryGroup group)
    {
        var menu = new ContextMenu();

        var rename = new MenuItem { Header = "重命名" };
        rename.Click += (_, _) => OpenGroupEditor(group);

        var remove = new MenuItem
        {
            Header = "删除分组",
            Foreground = (Brush)FindResource("DangerBrush"),
            IsEnabled = group.Id != EntryGroup.DefaultId
        };
        remove.Click += (_, _) =>
        {
            if (!_context.Confirm("删除分组", $"「{group.Name}」里的条目会移动到「默认」分组。", "删除"))
                return;

            _context.Data.DeleteGroup(group);
            _context.Data.Save();
            if (_groupId == group.Id)
            {
                _groupId = EntryGroup.DefaultId;
                ClipboardState.Instance.SetGroup(EntryGroup.DefaultId);
            }
            BuildChips();
            Reload();
            _context.Toast("分组已删除，内容并入「默认」");
        };

        menu.Items.Add(rename);
        menu.Items.Add(remove);
        return menu;
    }

    // ---------------------------------------------------------------- 新建 / 重命名分组的行内输入条

    private Border? _groupEditor;
    private TextBox? _groupEditorBox;

    private void OpenGroupEditor(EntryGroup? group)
    {
        CloseGroupEditor();

        var box = new TextBox
        {
            Style = (Style)FindResource("EditBox"),
            Height = 26,
            Text = group?.Name ?? string.Empty,
            MaxLength = 12,
            Margin = new Thickness(0, 0, 6, 0)
        };

        var ok = new Button
        {
            Content = "确定",
            Style = (Style)FindResource("GhostButton"),
            Height = 26,
            Padding = new Thickness(10, 0, 10, 0)
        };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(box, 0);
        Grid.SetColumn(ok, 1);
        row.Children.Add(box);
        row.Children.Add(ok);

        var panel = new Border
        {
            Background = Theme.Res("CardBg"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(9),
            Margin = new Thickness(8, 44, 8, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Child = row
        };
        Panel.SetZIndex(panel, 40);

        void Confirm()
        {
            var value = box.Text.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                _context.Toast("分组名不能为空");
                return;
            }

            CloseGroupEditor();
            if (group == null)
            {
                var created = _context.Data.AddGroup(value);
                _context.Data.Save();
                ExitEditMode();
                _groupId = created.Id;
                ClipboardState.Instance.SetGroup(created.Id);
                BuildChips();
                Reload();
                _context.Toast($"已新建分组「{value}」");
            }
            else
            {
                _context.Data.RenameGroup(group, value);
                _context.Data.Save();
                BuildChips();
                _context.Toast("已重命名");
            }
        }

        ok.Click += (_, _) => Confirm();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Confirm(); }
            else if (e.Key == Key.Escape) { e.Handled = true; CloseGroupEditor(); }
        };

        _groupEditor = panel;
        _groupEditorBox = box;
        Root.Children.Add(panel);
        box.Focus();
        box.SelectAll();
    }

    private void CloseGroupEditor()
    {
        if (_groupEditor == null) return;
        Root.Children.Remove(_groupEditor);
        _groupEditor = null;
        _groupEditorBox = null;
    }

    // ---------------------------------------------------------------- 列表

    public void Reload()
    {
        _rows.Clear();
        foreach (var entry in _context.Data.EntriesOf(_groupId))
        {
            var row = CreateRow(entry);
            row.IsSelected = _selected.Contains(entry.Id);
            _rows.Add(row);
        }

        // 选中的条目可能已经被删/被移走
        var alive = _rows.Select(r => r.Entry.Id).ToHashSet();
        _selected.RemoveWhere(id => !alive.Contains(id));

        // 条目数变了，分组标签上的计数要跟着走
        BuildChips();
        UpdateFooter();
    }

    private EntryRow CreateRow(Entry entry)
    {
        var (tag, tagBg, tagBorder, tagFg) = TagOf(entry);

        if (entry.Kind == EntryKind.Text)
        {
            return new EntryRow
            {
                Entry = entry,
                HasImage = false,
                ShowCheck = _editMode,
                Preview = Shorten(entry.Text),
                MetaVisible = false,
                TagText = tag,
                TagBackground = tagBg,
                TagBorder = tagBorder,
                TagForeground = tagFg
            };
        }

        var path = _context.Data.AbsolutePath(entry);
        var thumb = path == null ? null : LoadImage(path, 640);
        return new EntryRow
        {
            Entry = entry,
            HasImage = true,
            Image = thumb,
            ShowCheck = _editMode,
            Preview = string.Empty,
            MetaText = thumb == null ? "图片已丢失" : string.Empty,
            MetaVisible = thumb == null,
            TagText = tag,
            TagBackground = tagBg,
            TagBorder = tagBorder,
            TagForeground = tagFg
        };
    }

    private static (string Text, Brush Bg, Brush Border, Brush Fg) TagOf(Entry entry)
    {
        switch (entry.Source)
        {
            case "drag":
                return ("拖入", Theme.Tint("#7B5BD6"), Theme.Tint("#7B5BD6", 0.34), Theme.Accent("#7B5BD6"));
            case "screenshot":
                return ("截图", Theme.Tint("#22B07D"), Theme.Tint("#22B07D", 0.34), Theme.Accent("#22B07D"));
            default:
                return ("剪贴板", Theme.Res("LineBrush"), Theme.Res("InputBorderBrush"), Theme.Res("SubTextBrush"));
        }
    }

    private static Brush Hex(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void UpdateFooter()
    {
        int total = _rows.Count;
        int selected = _selected.Count;

        bool edit = _editMode;
        NormalFooter.Visibility = edit ? Visibility.Collapsed : Visibility.Visible;
        EditFooter.Visibility = edit ? Visibility.Visible : Visibility.Collapsed;
        EditHint.Visibility = edit ? Visibility.Visible : Visibility.Collapsed;

        CountText.Text = $"{total} 项";
        EditCountText.Text = $"已选 {selected} / {total}";
        ClipDeleteLabel.Text = selected > 0 ? $"删除 {selected}" : "删除";
        MoveButton.Content = selected > 0 ? $"↪ 移到分组 {selected}" : "↪ 移到分组";

        DeleteButton.IsEnabled = selected > 0;
        MoveButton.IsEnabled = selected > 0;
        DeleteButton.Opacity = selected > 0 ? 1 : 0.45;
        MoveButton.Opacity = selected > 0 ? 1 : 0.45;

        EmptyHint.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- 编辑态

    private void EnterEditMode()
    {
        _editMode = true;
        foreach (var row in _rows)
        {
            row.ShowCheck = true;
            row.IsSelected = _selected.Contains(row.Entry.Id);
        }
        UpdateFooter();
    }

    private void ExitEditMode()
    {
        bool dirty = _editMode || _selected.Count > 0 || _dragging;
        _editMode = false;
        _selected.Clear();
        ResetDrag();

        foreach (var row in _rows)
        {
            row.IsSelected = false;
            row.ShowCheck = false;
        }

        if (dirty) UpdateFooter();
    }

    private void Edit_Click(object sender, RoutedEventArgs e) => EnterEditMode();

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        ExitEditMode();
        _context.Toast("已退出编辑");
    }

    private void ToggleSelection(EntryRow row)
    {
        row.IsSelected = !row.IsSelected;
        if (row.IsSelected) _selected.Add(row.Entry.Id);
        else _selected.Remove(row.Entry.Id);
        UpdateFooter();
    }

    // ---------------------------------------------------------------- 鼠标：单击复制 / 双击编辑 / 拖动排序

    private void EntryList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 卡片上的「⋯」按钮自己处理
        if (FindAncestor<Button>(e.OriginalSource as DependencyObject) != null) return;

        var row = RowAt(e.OriginalSource as DependencyObject);
        if (row == null) return;

        if (_editMode)
        {
            _pressRow = row;
            _pressPoint = e.GetPosition(EntryList);
            return;
        }

        if (e.ClickCount >= 2)
        {
            CancelPendingClick();
            _pendingClickRow = null;
            OpenEditor(row);
            e.Handled = true;
            return;
        }

        ScheduleCopy(row);
    }

    private void EntryList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_editMode || _pressRow == null || e.LeftButton != MouseButtonState.Pressed) return;

        var position = e.GetPosition(EntryList);
        if (!_dragging)
        {
            if (Math.Abs(position.Y - _pressPoint.Y) < DragThreshold) return;
            _dragging = true;
            _pressRow.IsDragging = true;
            EntryList.CaptureMouse();
        }

        UpdateDropLine(position.Y);
        e.Handled = true;
    }

    private void EntryList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_editMode && _pressRow != null)
        {
            var row = _pressRow;
            if (_dragging) CommitDrop(row);
            else ToggleSelection(row);

            ResetDrag();
            _pressRow = null;
            return;
        }

        if (_dragging) ResetDrag();
    }

    private void UpdateDropLine(double y)
    {
        int index = _rows.Count;
        double lineY = EntryList.ActualHeight;

        for (int i = 0; i < _rows.Count; i++)
        {
            if (EntryList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement container) continue;

            var top = container.TranslatePoint(new Point(0, 0), EntryList).Y;
            var height = container.ActualHeight;

            if (y < top + height / 2)
            {
                index = i;
                lineY = top;
                break;
            }

            index = i + 1;
            lineY = top + height;
        }

        _dropIndex = index;
        lineY = Math.Max(0, Math.Min(lineY, Math.Max(0, EntryList.ActualHeight - 2)));

        DropLine.Width = Math.Max(0, EntryList.ActualWidth);
        Canvas.SetTop(DropLine, lineY);
        DropLine.Visibility = Visibility.Visible;
    }

    private void CommitDrop(EntryRow row)
    {
        if (_dropIndex < 0) return;

        int from = _rows.IndexOf(row);
        if (from < 0) return;

        int to = _dropIndex;
        if (to > from) to--;
        to = Math.Max(0, Math.Min(to, _rows.Count - 1));
        if (to == from) return;

        _rows.Move(from, to);
        _context.Data.ApplyGroupOrder(_groupId, _rows.Select(r => r.Entry).ToList());
        _context.Data.Save();
        _context.Toast("顺序已保存");
    }

    private void ResetDrag()
    {
        if (EntryList.IsMouseCaptured) EntryList.ReleaseMouseCapture();
        if (_pressRow != null) _pressRow.IsDragging = false;
        _dragging = false;
        _dropIndex = -1;
        DropLine.Visibility = Visibility.Collapsed;
    }

    // ---------------------------------------------------------------- 单击复制（延迟 220ms，让双击优先）

    private void ScheduleCopy(EntryRow row)
    {
        CancelPendingClick();
        _pendingClickRow = row;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ClickDelayMs) };
        timer.Tick += OnClickTimerTick;
        _clickTimer = timer;
        timer.Start();
    }

    private void OnClickTimerTick(object? sender, EventArgs e)
    {
        var row = _pendingClickRow;
        CancelPendingClick();
        _pendingClickRow = null;
        if (row != null) CopyRow(row);
    }

    private void CancelPendingClick()
    {
        if (_clickTimer == null) return;
        _clickTimer.Stop();
        _clickTimer.Tick -= OnClickTimerTick;
        _clickTimer = null;
    }

    private async void CopyRow(EntryRow row)
    {
        bool ok;
        if (row.Entry.Kind == EntryKind.Text)
        {
            ok = ClipboardHelper.TrySetText(row.Entry.Text);
        }
        else
        {
            var path = _context.Data.AbsolutePath(row.Entry);
            var full = path == null ? null : LoadImage(path, 0);
            ok = full != null && ClipboardHelper.TrySetImage(full);
        }

        _context.Toast(ok ? "已复制到剪贴板" : "复制失败，请重试");
        if (!ok) return;

        row.IsFlashing = true;
        await System.Threading.Tasks.Task.Delay(300);
        row.IsFlashing = false;
    }

    // ---------------------------------------------------------------- 双击编辑

    private void OpenEditor(EntryRow row)
    {
        if (row.Entry.Kind != EntryKind.Text)
        {
            _context.Toast("图片暂不支持编辑");
            return;
        }

        var text = _context.PromptMultiline("编辑内容", row.Entry.Text);
        if (text == null) return;
        if (string.IsNullOrWhiteSpace(text))
        {
            _context.Toast("内容不能为空");
            return;
        }

        row.Entry.Text = text;
        _context.Data.Save();
        Reload();
        _context.Toast("已保存修改");
    }

    // ---------------------------------------------------------------- 「⋯」条目菜单

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: EntryRow row } more) return;
        e.Handled = true;

        var menu = new ContextMenu
        {
            PlacementTarget = more,
            Placement = PlacementMode.Bottom
        };
        menu.Opened += (_, _) =>
        {
            var overflow = menu.ActualWidth - more.ActualWidth;
            if (overflow > 0) menu.HorizontalOffset -= overflow;
        };

        var copy = new MenuItem { Header = "复制" };
        copy.Click += (_, _) => CopyRow(row);
        menu.Items.Add(copy);

        if (row.Entry.Kind == EntryKind.Text)
        {
            var edit = new MenuItem { Header = "编辑内容" };
            edit.Click += (_, _) => OpenEditor(row);
            menu.Items.Add(edit);
        }

        var others = _context.Data.Groups.Where(g => g.Id != row.Entry.GroupId).ToList();
        var move = new MenuItem { Header = "移到其它分组", IsEnabled = others.Count > 0 };
        foreach (var group in others)
        {
            var target = group;
            var item = new MenuItem { Header = $"移到「{target.Name}」" };
            item.Click += (_, _) =>
            {
                _context.Data.MoveEntry(row.Entry, target.Id);
                _context.Data.Save();
                Reload();
                _context.Toast($"已移到「{target.Name}」");
            };
            move.Items.Add(item);
        }
        menu.Items.Add(move);

        var remove = new MenuItem { Header = "删除", Foreground = (Brush)FindResource("DangerBrush") };
        remove.Click += (_, _) =>
        {
            _context.Data.RemoveEntry(row.Entry);
            _context.Data.Save();
            _selected.Remove(row.Entry.Id);
            Reload();
            _context.Toast("已删除");
        };
        menu.Items.Add(remove);

        menu.IsOpen = true;
    }

    // ---------------------------------------------------------------- 批量操作

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = _rows.Where(r => r.IsSelected).Select(r => r.Entry).ToList();
        if (targets.Count == 0)
        {
            _context.Toast("先点条目左边的圆圈");
            return;
        }

        if (!_context.Confirm($"删除选中的 {targets.Count} 条？",
                $"只删当前分组里这 {targets.Count} 条，删了就找不回来了。", "删除"))
            return;

        foreach (var entry in targets) _context.Data.RemoveEntry(entry);
        _context.Data.Save();
        _selected.Clear();
        Reload();
        if (_rows.Count == 0) ExitEditMode();
        _context.Toast($"已删除 {targets.Count} 条");
    }

    private void MoveSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = _rows.Where(r => r.IsSelected).Select(r => r.Entry).ToList();
        if (targets.Count == 0)
        {
            _context.Toast("先点条目左边的圆圈");
            return;
        }

        var others = _context.Data.Groups.Where(g => g.Id != _groupId).ToList();
        if (others.Count == 0)
        {
            _context.Toast("只有一个分组，先点 ＋ 新建分组");
            return;
        }

        var menu = new ContextMenu();
        foreach (var group in others)
        {
            var target = group;
            var item = new MenuItem { Header = $"移到「{target.Name}」" };
            item.Click += (_, _) => MoveTo(target, targets);
            menu.Items.Add(item);
        }

        menu.PlacementTarget = MoveButton;
        menu.Placement = PlacementMode.Top;
        // 右对齐按钮，避免菜单贴着窗口右边缘被截断
        menu.Opened += (_, _) =>
        {
            var overflow = menu.ActualWidth - MoveButton.ActualWidth;
            if (overflow > 0) menu.HorizontalOffset -= overflow;
        };
        menu.IsOpen = true;
    }

    private void MoveTo(EntryGroup group, List<Entry> targets)
    {
        foreach (var entry in targets) _context.Data.MoveEntry(entry, group.Id);
        _context.Data.Save();
        _selected.Clear();
        Reload();
        _context.Toast($"已把 {targets.Count} 条移到「{group.Name}」");
    }

    // ---------------------------------------------------------------- 右键收一条

    private ContextMenu BuildPasteMenu()
    {
        var menu = new ContextMenu();
        var paste = new MenuItem { Header = "收一条（Ctrl+V）" };
        paste.Click += (_, _) => _context.PasteFromClipboard();
        menu.Items.Add(paste);
        return menu;
    }

    private void EntryList_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // 编辑态不弹；右键点在条目上也不弹（只有列表空白处才收）
        if (_editMode || RowAt(e.OriginalSource as DependencyObject) != null)
        {
            e.Handled = true;
        }
    }

    // ---------------------------------------------------------------- 清空

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        var group = _context.Data.GetGroup(_groupId);
        int count = _context.Data.CountOf(_groupId);
        if (count == 0)
        {
            _context.Toast($"「{group.Name}」已经是空的");
            return;
        }

        if (!_context.Confirm($"清空「{group.Name}」？",
                $"该分组下 {count} 条内容会被删除，其它分组不受影响。删了就找不回来了。", "清空"))
            return;

        _context.Data.ClearGroup(_groupId);
        _context.Data.Save();
        _selected.Clear();
        Reload();
        _context.Toast($"已清空「{group.Name}」");
    }

    // ---------------------------------------------------------------- 工具

    private EntryRow? RowAt(DependencyObject? source)
    {
        if (source == null) return null;
        var container = ItemsControl.ContainerFromElement(EntryList, source) as ListBoxItem;
        return container?.DataContext as EntryRow;
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source != null && source is not T)
        {
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return source as T;
    }

    private static string Shorten(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length <= 400) return trimmed;

        // 长文本保留首尾，便于识别
        const int head = 280;
        const int tail = 80;
        return trimmed.Substring(0, head) + " … " + trimmed.Substring(trimmed.Length - tail);
    }

    private static BitmapSource? LoadImage(string path, int decodeWidth)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}

public sealed class EntryRow : INotifyPropertyChanged
{
    private bool _isSelected;
    private bool _showCheck;
    private bool _isDragging;
    private bool _isFlashing;

    public Entry Entry { get; init; } = new();

    public string Preview { get; init; } = string.Empty;

    public bool HasImage { get; init; }

    public BitmapSource? Image { get; init; }

    public string MetaText { get; init; } = string.Empty;

    public bool MetaVisible { get; init; }

    public string TagText { get; init; } = "剪贴板";

    public Brush TagBackground { get; init; } = Brushes.White;

    public Brush TagBorder { get; init; } = Brushes.Gray;

    public Brush TagForeground { get; init; } = Brushes.Gray;

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public bool ShowCheck
    {
        get => _showCheck;
        set => Set(ref _showCheck, value);
    }

    public bool IsDragging
    {
        get => _isDragging;
        set => Set(ref _isDragging, value);
    }

    public bool IsFlashing
    {
        get => _isFlashing;
        set => Set(ref _isFlashing, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set(ref bool field, bool value, [CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}


