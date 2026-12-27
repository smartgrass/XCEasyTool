using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using EasyTool.App.Services;
using EasyTool.Core.Apps;
using EasyTool.Core.Models;
using EasyTool.Core.Storage;

namespace EasyTool.App.Views;

/// <summary>快速启动：把文件或文件夹拖进来当方格快捷方式，点方格打开，支持拖动排序与批量删除。</summary>
public partial class QuickLaunchView : UserControl
{
    private const int Columns = 4;
    private const double DragThreshold = 6;
    private const double IconSize = 56;

    private readonly IAppContext _context;

    private string _groupId = QuickGroupDefaults.DefaultId;
    private List<QuickItem> _items = new();
    private readonly HashSet<string> _selected = new();
    private bool _editMode;

    private QuickItem? _pressItem;
    private Point _pressPoint;
    private bool _dragging;
    private FrameworkElement? _draggedTile;

    private QuickItem? _editing;

    public QuickLaunchView(IAppContext context)
    {
        InitializeComponent();
        _context = context;
        Reload();
    }

    public void Reload()
    {
        if (!_context.Data.QuickGroups.Any(g => g.Id == _groupId)) _groupId = QuickGroupDefaults.DefaultId;

        _items = _context.Data.QuickItemsOf(_groupId);
        _selected.Clear();
        BuildChips();
        Render();
    }

    // ================================================================ 绘制

    private void Render()
    {
        TileGrid.Children.Clear();
        TileGrid.ColumnDefinitions.Clear();
        TileGrid.RowDefinitions.Clear();

        for (int c = 0; c < Columns; c++)
        {
            TileGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });
        }

        var rows = Math.Max(1, (_items.Count + Columns - 1) / Columns);
        for (int r = 0; r < rows; r++)
        {
            TileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (int i = 0; i < _items.Count; i++)
        {
            var tile = BuildTile(_items[i]);
            Grid.SetColumn(tile, i % Columns);
            Grid.SetRow(tile, i / Columns);
            TileGrid.Children.Add(tile);
        }

        bool empty = _items.Count == 0;
        EmptyHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;

        var group = _context.Data.GetQuickGroup(_groupId);
        HintText.Text = _editMode
            ? $"已选 {_selected.Count} 项 · 点方格勾选，勾一个后可编辑标题和路径，勾多个可移到别的分组"
            : $"{group.Name} · {_items.Count} 项 · 把文件或文件夹拖进窗口即可添加 · 拖动方格可排序";

        UpdateFooter();
    }

    // ================================================================ 分组

    private void BuildChips()
    {
        var groups = _context.Data.QuickGroups;
        if (!groups.Any(g => g.Id == _groupId)) _groupId = QuickGroupDefaults.DefaultId;

        ChipHost.Children.Clear();
        foreach (var group in groups)
        {
            int count = _context.Data.QuickCountOf(group.Id);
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
                var target = (EntryGroup)((Button)s).Tag;
                SwitchGroup(target.Id);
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

    /// <summary>切换分组：先退出编辑态，再重画。</summary>
    private void SwitchGroup(string groupId)
    {
        if (_groupId == groupId) return;

        ExitEditMode();
        _groupId = groupId;
        _items = _context.Data.QuickItemsOf(_groupId);
        _selected.Clear();
        BuildChips();
        Render();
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
            IsEnabled = group.Id != QuickGroupDefaults.DefaultId
        };
        remove.Click += (_, _) =>
        {
            if (!_context.Confirm("删除分组", $"「{group.Name}」里的快捷方式会移动到「默认」分组。", "删除"))
                return;

            _context.Data.DeleteQuickGroup(group);
            _context.Data.Save();
            if (_groupId == group.Id)
            {
                ExitEditMode();
                _groupId = QuickGroupDefaults.DefaultId;
            }
            Reload();
            _context.Toast("分组已删除，内容并入「默认」");
        };

        menu.Items.Add(rename);
        menu.Items.Add(remove);
        return menu;
    }

    // ---------------------------------------------------------------- 新建 / 重命名分组的行内输入条

    private Border? _groupEditor;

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

        // 输入条挂在分组栏正下方（用 Canvas 定位，避免挤压布局）
        double top = GroupBar.ActualHeight > 0 ? GroupBar.ActualHeight + 2 : 42;
        double width = Math.Max(180, Root.ActualWidth - 16);
        var panel = new Border
        {
            Background = Theme.Res("CardBg"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(9),
            Width = width,
            Child = row
        };
        Canvas.SetLeft(panel, 8);
        Canvas.SetTop(panel, top);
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
                var created = _context.Data.AddQuickGroup(value);
                _context.Data.Save();
                ExitEditMode();
                _groupId = created.Id;
                Reload();
                _context.Toast($"已新建分组「{value}」");
            }
            else
            {
                _context.Data.RenameQuickGroup(group, value);
                _context.Data.Save();
                BuildChips();
                Render();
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
        OverlayLayer.Children.Add(panel);
        box.Focus();
        box.SelectAll();
    }

    private void CloseGroupEditor()
    {
        if (_groupEditor == null) return;
        OverlayLayer.Children.Remove(_groupEditor);
        _groupEditor = null;
    }

    // ================================================================ 绘制

    private FrameworkElement BuildTile(QuickItem item)
    {
        var missing = !Exists(item.Path);
        var kind = KindOf(item.Path);

        // ---- 图标：优先用文件自己的真实图标（拖进来的豆包就显示豆包图标），取不到才用分类色块
        var real = FileIcons.Load(item.Path);

        var icon = new Border
        {
            Width = IconSize,
            Height = IconSize,
            CornerRadius = new CornerRadius(14),
            HorizontalAlignment = HorizontalAlignment.Center,
            Effect = new DropShadowEffect
            {
                BlurRadius = 10,
                ShadowDepth = 4,
                Direction = 270,
                Opacity = 0.13,
                Color = Color.FromRgb(23, 28, 38)
            }
        };

        FrameworkElement iconContent;

        if (real != null)
        {
            icon.Background = Theme.Res("SoftBgBrush");
            icon.BorderBrush = Theme.Res("SoftBorderBrush");
            icon.BorderThickness = new Thickness(1);
            iconContent = new Image
            {
                Source = real,
                Width = 46,
                Height = 46,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        else
        {
            icon.Background = new LinearGradientBrush(Theme.Hex(kind.From), Theme.Hex(kind.To), 45);
            var kindIcon = AppIcons.Load(kind.IconName);
            if (kindIcon != null)
            {
                iconContent = new Image
                {
                    Source = kindIcon,
                    Width = 46,
                    Height = 46,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            else
            {
                iconContent = new TextBlock
                {
                    Text = kind.Glyph,
                    FontSize = 25,
                    FontFamily = new FontFamily("Segoe UI Emoji"),
                    Foreground = Theme.Res("TextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
        }

        // ---- 右上角扩展名徽标
        var badge = new Border
        {
            Background = Theme.Res("CardBg"),
            BorderBrush = Theme.Res("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4, 1, 4, 1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -6, -6, 0),
            Child = new TextBlock
            {
                Text = kind.Badge,
                FontSize = 8,
                Foreground = Theme.Res("SubTextBrush")
            }
        };
        icon.Child = new Grid
        {
            Children = { iconContent, badge }
        };

        // ---- 编辑态勾选圈
        var check = new Border
        {
            Width = 18,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Background = Theme.Res("CardBg"),
            BorderBrush = Theme.Res("InputBorderBrush"),
            BorderThickness = new Thickness(1.5),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-4, -4, 0, 0),
            Visibility = _editMode ? Visibility.Visible : Visibility.Collapsed
        };
        var tick = new TextBlock
        {
            Text = "✓",
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        check.Child = tick;

        if (_selected.Contains(item.Id))
        {
            check.Background = Theme.Res("PrimaryBrush");
            check.BorderBrush = Theme.Res("PrimaryBrush");
            tick.Visibility = Visibility.Visible;
        }

        // ---- 标题
        var label = new TextBlock
        {
            Text = item.DisplayTitle,
            FontSize = 11,
            LineHeight = 13.75,
            MaxWidth = 68,
            MaxHeight = 28,
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Theme.Res("TextBrush")
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        stack.Children.Add(icon);
        stack.Children.Add(label);

        var host = new Grid();
        host.Children.Add(stack);
        host.Children.Add(check);

        var tile = new Border
        {
            Child = host,
            Margin = new Thickness(4, 8, 4, 8),
            Padding = new Thickness(4, 6, 4, 4),
            CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent,
            Cursor = _editMode ? Cursors.Hand : Cursors.Arrow,
            Tag = item,
            ToolTip = missing ? item.Path + "\n（路径不存在）" : item.Path
        };

        if (missing) tile.Opacity = 0.45;

        tile.MouseEnter += (_, _) => tile.Background = Theme.Res("HoverBrush");
        tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
        tile.ContextMenu = BuildMenu(item);

        return tile;
    }

    private ContextMenu BuildMenu(QuickItem item)
    {
        var menu = new ContextMenu();
        var missing = !Exists(item.Path);

        var open = new MenuItem { Header = missing ? "路径已失效" : "打开", IsEnabled = !missing };
        open.Click += (_, _) => Open(item);
        menu.Items.Add(open);

        var reveal = new MenuItem { Header = "在资源管理器中显示", IsEnabled = !missing };
        reveal.Click += (_, _) => Reveal(item);
        menu.Items.Add(reveal);

        var parent = new MenuItem { Header = "打开所在目录", IsEnabled = !missing };
        parent.Click += (_, _) => OpenParent(item);
        menu.Items.Add(parent);

        menu.Items.Add(new Separator());

        var remove = new MenuItem { Header = "从列表移除" };
        remove.Click += (_, _) => RemoveItems(new List<QuickItem> { item });
        menu.Items.Add(remove);

        return menu;
    }

    // ================================================================ 鼠标：点击打开 / 编辑勾选 / 拖动排序

    private void TileGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var tile = TileAt(e.OriginalSource as DependencyObject);
        if (tile?.Tag is not QuickItem item) return;

        _pressItem = item;
        _pressPoint = e.GetPosition(TileGrid);
        _draggedTile = tile;
    }

    private void TileGrid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressItem == null || e.LeftButton != MouseButtonState.Pressed) return;

        var position = e.GetPosition(TileGrid);

        if (!_dragging)
        {
            if (Math.Abs(position.Y - _pressPoint.Y) < DragThreshold &&
                Math.Abs(position.X - _pressPoint.X) < DragThreshold) return;

            _dragging = true;
            if (_draggedTile != null) _draggedTile.Opacity = 0.35;
            Mouse.OverrideCursor = Cursors.SizeAll;
            TileGrid.CaptureMouse();
        }

        // 指针落在哪个方格的范围内，就把拖动项移到那个位置（像手机桌面一样实时换位）
        var target = TileAt(position);
        if (target?.Tag is not QuickItem over) return;

        int from = _items.IndexOf(_pressItem);
        int to = _items.IndexOf(over);
        if (from < 0 || to < 0 || from == to) return;

        _items.RemoveAt(from);
        _items.Insert(to, _pressItem);
        Render();

        // Render 重建了方格，重新抓住当前项的可视元素
        _draggedTile = TileGrid.Children.OfType<FrameworkElement>()
            .FirstOrDefault(t => ReferenceEquals(t.Tag, _pressItem));
        if (_draggedTile != null) _draggedTile.Opacity = 0.35;

        e.Handled = true;
    }

    private void TileGrid_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var item = _pressItem;
        bool dragged = _dragging;

        if (TileGrid.IsMouseCaptured) TileGrid.ReleaseMouseCapture();
        Mouse.OverrideCursor = null;

        if (_draggedTile != null) _draggedTile.Opacity = 1;
        _dragging = false;
        _pressItem = null;
        _draggedTile = null;

        if (item == null) return;

        if (dragged)
        {
            _context.Data.ApplyQuickOrder(_groupId, _items);
            _context.Data.Save();
            _context.Toast("顺序已保存");
            Render();
            return;
        }

        if (_editMode) ToggleSelection(item);
        else Open(item);

        e.Handled = true;
    }

    private FrameworkElement? TileAt(DependencyObject? source) => TileAt(source, TileGrid);

    private FrameworkElement? TileAt(Point point)
    {
        return TileGrid.Children.OfType<FrameworkElement>().FirstOrDefault(t =>
        {
            try
            {
                var origin = t.TranslatePoint(new Point(0, 0), TileGrid);
                return new Rect(origin, t.RenderSize).Contains(point);
            }
            catch
            {
                return false;
            }
        });
    }

    private static FrameworkElement? TileAt(DependencyObject? source, DependencyObject root)
    {
        while (source != null && !ReferenceEquals(source, root))
        {
            if (source is FrameworkElement element && element.Tag is QuickItem) return element;
            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    // ================================================================ 编辑模式

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        _editMode = true;
        _selected.Clear();
        UpdateFooter();
        Render();
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        ExitEditMode();
        _context.Toast("已退出编辑");
    }

    private void ExitEditMode()
    {
        if (!_editMode) return;
        _editMode = false;
        _selected.Clear();
        UpdateFooter();
        Render();
    }

    private void ToggleSelection(QuickItem item)
    {
        if (!_selected.Remove(item.Id)) _selected.Add(item.Id);
        UpdateFooter();
        Render();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_selected.Count == _items.Count) _selected.Clear();
        else foreach (var item in _items) _selected.Add(item.Id);

        UpdateFooter();
        Render();
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = _items.Where(i => _selected.Contains(i.Id)).ToList();
        if (targets.Count == 0)
        {
            _context.Toast("先勾选要删除的方格");
            return;
        }

        if (!_context.Confirm("删除快捷方式", $"确定删除勾选的 {targets.Count} 个快捷方式？\n（只移除列表里的入口，不会删除文件）", "删除"))
            return;

        RemoveItems(targets);
    }

    private void RemoveItems(List<QuickItem> targets)
    {
        foreach (var item in targets)
        {
            _selected.Remove(item.Id);
            _context.Data.RemoveQuick(item);
        }

        _context.Data.Save();
        _context.Toast($"已移除 {targets.Count} 项");

        _items = _context.Data.QuickItemsOf(_groupId);
        BuildChips();
        Render();
    }

    // ================================================================ 移到分组

    private void MoveSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = _items.Where(i => _selected.Contains(i.Id)).ToList();
        if (targets.Count == 0)
        {
            _context.Toast("先勾选要移动的方格");
            return;
        }

        var others = _context.Data.QuickGroups.Where(g => g.Id != _groupId).ToList();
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
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        // 右对齐按钮，避免菜单贴着窗口右边缘被截断
        menu.Opened += (_, _) =>
        {
            var overflow = menu.ActualWidth - MoveButton.ActualWidth;
            if (overflow > 0) menu.HorizontalOffset -= overflow;
        };
        menu.IsOpen = true;
    }

    private void MoveTo(EntryGroup group, List<QuickItem> targets)
    {
        foreach (var item in targets) _context.Data.MoveQuick(item, group.Id);
        _context.Data.Save();

        _selected.Clear();
        _items = _context.Data.QuickItemsOf(_groupId);
        if (_items.Count == 0) ExitEditMode();
        BuildChips();
        Render();
        _context.Toast($"已把 {targets.Count} 项移到「{group.Name}」");
    }

    private void EditOne_Click(object sender, RoutedEventArgs e)
    {
        var item = _items.FirstOrDefault(i => _selected.Contains(i.Id));
        if (item == null)
        {
            _context.Toast("先勾选一个方格");
            return;
        }

        ShowEditDialog(item);
    }

    private void UpdateFooter()
    {
        NormalFooter.Visibility = _editMode ? Visibility.Collapsed : Visibility.Visible;
        EditFooter.Visibility = _editMode ? Visibility.Visible : Visibility.Collapsed;

        CountText.Text = $"共 {_items.Count} 项";

        if (!_editMode) return;

        EditCountText.Text = _selected.Count == 0 ? "未选择" : $"已选 {_selected.Count} / {_items.Count}";
        QuickDeleteLabel.Text = _selected.Count > 0 ? $"删除({_selected.Count})" : "删除";
        EditOneButton.Visibility = _selected.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
        SelectAllButton.Content = _selected.Count == _items.Count && _items.Count > 0 ? "取消全选" : "全选";
    }

    // ================================================================ 编辑弹窗

    private void ShowEditDialog(QuickItem item)
    {
        _editing = item;
        TitleBox.Text = item.DisplayTitle;
        PathBox.Text = item.Path;
        DialogLayer.Visibility = Visibility.Visible;
        TitleBox.Focus();
        TitleBox.SelectAll();
    }

    private void HideEditDialog()
    {
        _editing = null;
        DialogLayer.Visibility = Visibility.Collapsed;
    }

    private void DialogCancel_Click(object sender, RoutedEventArgs e) => HideEditDialog();

    private void DialogMask_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => HideEditDialog();

    private void DialogSave_Click(object sender, RoutedEventArgs e)
    {
        if (_editing == null) return;

        var path = PathBox.Text.Trim().Trim('"');
        if (path.Length == 0)
        {
            _context.Toast("路径不能为空");
            PathBox.Focus();
            return;
        }

        _editing.Path = path;
        var title = TitleBox.Text.Trim();
        _editing.Title = title.Length == 0 ? null : title;

        _context.Data.Save();
        HideEditDialog();
        Render();
        _context.Toast("已保存");
    }

    // ================================================================ 拖入添加

    private void Root_DragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = DragDropEffects.Copy;
        DropZone.Visibility = Visibility.Visible;
        e.Handled = true;
    }

    private void Root_DragLeave(object sender, DragEventArgs e)
    {
        DropZone.Visibility = Visibility.Collapsed;
    }

    private void Root_Drop(object sender, DragEventArgs e)
    {
        DropZone.Visibility = Visibility.Collapsed;

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            e.Handled = true;
            return;
        }

        int added = 0, existed = 0;
        foreach (var file in files)
        {
            var item = _context.Data.AddQuick(file, _groupId);
            if (item != null) added++;
            else existed++;
        }

        if (added > 0)
        {
            _context.Data.Save();
            _items = _context.Data.QuickItemsOf(_groupId);
            BuildChips();
            Render();
        }

        _context.Toast(added > 0
            ? $"已添加 {added} 项" + (existed > 0 ? $"，{existed} 项已在列表中" : string.Empty)
            : "这些已经在列表里了");

        e.Handled = true;
    }

    // ================================================================ 打开

    private void Open(QuickItem item)
    {
        if (Directory.Exists(item.Path))
        {
            Launch("explorer.exe", item.Path, item.Path);
            return;
        }

        if (!File.Exists(item.Path))
        {
            _context.Toast("路径已失效，可在编辑里改路径");
            return;
        }

        var dir = Path.GetDirectoryName(item.Path);
        Launch(item.Path, string.Empty, dir);
    }

    private void Reveal(QuickItem item)
    {
        if (Directory.Exists(item.Path))
        {
            Launch("explorer.exe", item.Path, item.Path);
            return;
        }

        Launch("explorer.exe", "/select,\"" + item.Path + "\"", Path.GetDirectoryName(item.Path));
    }

    private void OpenParent(QuickItem item)
    {
        var dir = Directory.Exists(item.Path) ? item.Path : Path.GetDirectoryName(item.Path);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            _context.Toast("目录不存在");
            return;
        }

        Launch("explorer.exe", dir, dir);
    }

    private void Launch(string file, string arguments, string? workingDir)
    {
        try
        {
            var info = new ProcessStartInfo(file)
            {
                UseShellExecute = true,
                Arguments = arguments
            };

            if (!string.IsNullOrEmpty(workingDir) && Directory.Exists(workingDir))
                info.WorkingDirectory = workingDir;

            Process.Start(info);
        }
        catch (Exception ex)
        {
            Log.Warn("打开快捷方式失败：" + file, ex);
            _context.Toast("打开失败：" + ex.Message);
        }
    }

    // ================================================================ 类型识别

    private readonly record struct KindInfo(string Glyph, string IconName, string From, string To, string Badge);

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static KindInfo KindOf(string path)
    {
        if (Directory.Exists(path) || (path.EndsWith("\\", StringComparison.Ordinal) && !File.Exists(path)))
            return new KindInfo("📁", "folder", "#F2B01E", "#FFD66B", "DIR");

        var ext = Path.GetExtension(path).ToLowerInvariant();

        return ext switch
        {
            ".exe" or ".bat" or ".cmd" or ".msi" or ".lnk" => new KindInfo("⚙️", "gear", "#4A5568", "#8A93A0", "EXE"),
            ".doc" or ".docx" or ".txt" or ".md" or ".pdf" or ".rtf" => new KindInfo("📄", "doc", "#2B6CF6", "#79A6FF", Badge(ext)),
            ".xls" or ".xlsx" or ".csv" => new KindInfo("📊", "sheet", "#24A148", "#5BD38B", Badge(ext)),
            ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp" or ".svg" => new KindInfo("🖼️", "image", "#7B5BD6", "#B79BF2", Badge(ext)),
            ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" => new KindInfo("🎬", "video", "#E5484D", "#FF8A8E", Badge(ext)),
            ".zip" or ".7z" or ".rar" or ".tar" or ".gz" => new KindInfo("🗜️", "zip", "#F0842B", "#FFB766", Badge(ext)),
            _ => new KindInfo("📦", "package", "#7A8798", "#AEB8C4", Badge(ext))
        };
    }

    private static string Badge(string ext)
    {
        var name = ext.TrimStart('.').ToUpperInvariant();
        return name.Length == 0 ? "FILE" : name.Length > 4 ? name[..4] : name;
    }
}
