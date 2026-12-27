using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using EasyTool.App.Services;
using EasyTool.Core.Apps;
using EasyTool.Core.Models;

namespace EasyTool.App.Views;

/// <summary>
/// 模拟点击：点键 / 脚本 / 宏 三页。全局钩子常驻，切到别的页面也生效（见 Services\InputHooks）。
/// </summary>
public partial class ClickerView : UserControl
{
    private const int Columns = 4;
    private const double DragThreshold = 6;
    private const double CapSize = 56;

    private readonly IAppContext _context;

    // ---- 点键页状态 ----
    private List<ClickPoint> _points = new();
    private readonly HashSet<string> _selected = new();
    private bool _editMode;

    /// <summary>当前生效的点键分组：只有这一组会挂热键、显示模拟键。</summary>
    private string _groupId = ClickGroupDefaults.DefaultId;

    private Border? _groupEditor;

    private ClickPoint? _pressPoint;
    private Point _pressPos;
    private bool _dragging;
    private FrameworkElement? _draggedTile;

    private ClickPoint? _editing;
    private bool _capturingKey;
    private bool _capturingStopKey;
    private bool _syncingDialog;

    // ---- 页签与脚本 / 宏状态 ----
    private string _tab = "points";
    private List<ClickScript> _scripts = new();
    private List<ClickMacro> _macros = new();
    private int _curScript;
    private int _runningStep = -1;
    private bool _recording;
    private DispatcherTimer? _recTimer;
    private DateTime _recStart;

    private ClickStep? _editingStep;
    private int _editingStepIndex = -1;
    private bool _stepGrabbing;

    // 回放设置
    private double _playSpeed = 1.0;
    private bool _playInfinite;
    private bool _playHideWindow = true;
    private int _playRepeat = 1;

    public ClickerView(IAppContext context)
    {
        InitializeComponent();
        _context = context;

        MasterSwitch.IsChecked = _context.Data.Settings.ClickerEnabled;
        FloatSwitch.IsChecked = _context.Data.Settings.ClickerShowFloatKeys;
        _groupId = _context.Data.Settings.ClickerGroupId;
        if (!_context.Data.ClickGroups.Any(g => g.Id == _groupId)) _groupId = ClickGroupDefaults.DefaultId;
        Reload();

        InputHooks.Instance.Triggered += OnPointTriggered;
        InputHooks.Instance.StopRequested += OnStopRequested;
        InputHooks.Instance.RecordToggleRequested += OnRecordToggle;
        InputHooks.Instance.RecordStopRequested += OnRecordStop;
        InputHooks.Instance.RecordStepAdded += OnRecordStepAdded;

        ScriptRunner.Instance.Progress += OnScriptProgress;
        ScriptRunner.Instance.Finished += OnScriptFinished;
        MacroPlayer.Instance.Progress += OnMacroProgress;
        MacroPlayer.Instance.Finished += OnMacroFinished;

        Unloaded += (_, _) =>
        {
            InputHooks.Instance.Triggered -= OnPointTriggered;
            InputHooks.Instance.StopRequested -= OnStopRequested;
            InputHooks.Instance.RecordToggleRequested -= OnRecordToggle;
            InputHooks.Instance.RecordStopRequested -= OnRecordStop;
            InputHooks.Instance.RecordStepAdded -= OnRecordStepAdded;

            ScriptRunner.Instance.Progress -= OnScriptProgress;
            ScriptRunner.Instance.Finished -= OnScriptFinished;
            MacroPlayer.Instance.Progress -= OnMacroProgress;
            MacroPlayer.Instance.Finished -= OnMacroFinished;

            _recTimer?.Stop();

            // 视图离场时撤掉悬浮键，免得留在屏幕上却点了没反应
            FloatingKeys.HideAll();
        };

        Loaded += (_, _) =>
        {
            if (IsLoaded) RefreshHooks();
        };
    }

    public void Reload()
    {
        // 分组可能被删掉了，兜底回默认组
        if (!_context.Data.ClickGroups.Any(g => g.Id == _groupId)) _groupId = ClickGroupDefaults.DefaultId;

        _points = _context.Data.ClickPointsOf(_groupId);
        _scripts = _context.Data.ClickScriptsList();
        _macros = _context.Data.ClickMacrosList();
        _selected.Clear();
        RefreshHooks();
        RenderAll();
    }

    /// <summary>把当前点键、总开关与编辑态同步给全局钩子和漂浮的模拟键（只算当前分组）。</summary>
    private void RefreshHooks()
    {
        var s = _context.Data.Settings;
        InputHooks.Instance.Refresh(_points, s.ClickerEnabled, s.ClickerRestoreCursor, s.ClickerDelayMs,
            s.ClickerStopKey, s.ClickerAllowSingleKey, s.ClickerShowClickEffect);

        FloatingKeys.Refresh(_points, s.ClickerShowFloatKeys, _editMode, s.ClickerFloatOpacity, _editing?.Id,
            OnFloatKeyMoved);
    }

    /// <summary>拖动模拟键后：直接改这颗点键的坐标。</summary>
    private void OnFloatKeyMoved(ClickPoint point)
    {
        _context.Data.Save();
        Render();
        _context.Toast($"「{point.Name}」坐标改为 ({point.X}, {point.Y})");
    }

    /// <summary>新建 / 编辑弹层里拖动草稿键帽：坐标实时回填到输入框。</summary>
    private void OnDraftMoved(int x, int y)
    {
        _syncingDialog = true;
        XBox.Text = x.ToString();
        YBox.Text = y.ToString();
        _syncingDialog = false;
    }

    /// <summary>当前急停键（没设过就是 F12），只用于界面文案。</summary>
    private string StopKeyText
    {
        get
        {
            var key = _context.Data.Settings.ClickerStopKey;
            return string.IsNullOrWhiteSpace(key) ? "F12" : key;
        }
    }

    private void OnPointTriggered(ClickPoint point)
    {
        Dispatcher.BeginInvoke(new Action(() => _context.Toast($"已点击「{point.Name}」({point.X}, {point.Y})")));
    }

    private void OnStopRequested()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            bool did = false;
            if (ScriptRunner.Instance.IsRunning)
            {
                ScriptRunner.Instance.Stop();
                did = true;
            }

            if (MacroPlayer.Instance.IsRunning)
            {
                MacroPlayer.Instance.Stop();
                did = true;
            }

            if (_recording)
            {
                StopRecording();
                did = true;
            }

            _context.Toast(did ? $"{StopKeyText} 急停：已中断" : $"{StopKeyText} 急停：当前没有在跑的任务");
        }));
    }

    // ================================================================ 总开关

    private void MasterSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        var on = MasterSwitch.IsChecked == true;
        _context.Data.Settings.ClickerEnabled = on;
        _context.Data.Save();
        RefreshHooks();
        MasterLabel.Foreground = on
            ? (Brush)FindResource("PrimaryBrush")
            : (Brush)FindResource("SubTextBrush");
        RenderAll();
        _context.Toast(on ? "总开关已打开，热键生效" : "总开关已关闭，所有触发键暂停");
    }

    // ================================================================ 显示模拟键

    private void FloatSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;

        var on = FloatSwitch.IsChecked == true;
        var s = _context.Data.Settings;
        if (s.ClickerShowFloatKeys == on)
        {
            UpdateFloatBar();
            return;
        }

        s.ClickerShowFloatKeys = on;
        _context.Data.Save();
        RefreshHooks();
        UpdateFloatBar();
        _context.Toast(on ? "模拟键已显示，只在编辑模式可拖" : "模拟键已隐藏");
    }

    private void UpdateFloatBar()
    {
        var s = _context.Data.Settings;

        if (FloatSwitch.IsChecked != s.ClickerShowFloatKeys)
        {
            FloatSwitch.IsChecked = s.ClickerShowFloatKeys;
        }

        int usable = _points.Count(p => p.Enabled);

        if (!s.ClickerShowFloatKeys)
        {
            FloatTip.Text = "关闭中，屏幕上不显示";
            return;
        }

        FloatTip.Text = usable == 0
            ? "还没有启用的点键"
            : _editMode
                ? $"{usable} 个 · 拖动可改坐标"
                : $"{usable} 个 · 不挡别的窗口";
    }

    // ================================================================ 页签

    private void RenderAll()
    {
        RenderTabs();

        PointsHost.Visibility = _tab == "points" ? Visibility.Visible : Visibility.Collapsed;
        ScriptsHost.Visibility = _tab == "scripts" ? Visibility.Visible : Visibility.Collapsed;
        MacrosHost.Visibility = _tab == "macros" ? Visibility.Visible : Visibility.Collapsed;

        // 分组是点键页的东西，脚本 / 宏页不显示
        GroupBar.Visibility = _tab == "points" ? Visibility.Visible : Visibility.Collapsed;

        if (_tab == "points")
        {
            BuildChips();
            Render();
        }
        else if (_tab == "scripts") RenderScripts();
        else RenderMacros();

        UpdateFooter();
    }

    // ================================================================ 点键分组

    private void BuildChips()
    {
        var groups = _context.Data.ClickGroups;
        if (!groups.Any(g => g.Id == _groupId)) _groupId = ClickGroupDefaults.DefaultId;

        ChipHost.Children.Clear();
        foreach (var group in groups)
        {
            int count = _context.Data.ClickCountOf(group.Id);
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

            chip.Click += (s, _) => SwitchGroup(((EntryGroup)((Button)s).Tag).Id);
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

    /// <summary>切换分组：这一组的点键才挂热键、才显示模拟键。</summary>
    private void SwitchGroup(string groupId)
    {
        if (_groupId == groupId) return;

        _editMode = false;
        _selected.Clear();
        _groupId = groupId;
        _context.Data.Settings.ClickerGroupId = groupId;
        _context.Data.Save();

        _points = _context.Data.ClickPointsOf(_groupId);
        RefreshHooks();
        RenderAll();
        UpdateHintText();

        var usable = _points.Count(p => p.Enabled);
        _context.Toast($"切到「{_context.Data.GetClickGroup(groupId).Name}」：这一组 {usable} 个键生效，其它组暂停");
    }

    private ContextMenu BuildGroupMenu(EntryGroup group)
    {
        var menu = new ContextMenu();

        var rename = new MenuItem { Header = "重命名" };
        rename.Click += (_, _) => OpenGroupEditor(group);
        menu.Items.Add(rename);

        var remove = new MenuItem
        {
            Header = "删除分组",
            Foreground = (Brush)FindResource("DangerBrush"),
            IsEnabled = group.Id != ClickGroupDefaults.DefaultId
        };
        remove.Click += (_, _) =>
        {
            int count = _context.Data.ClickCountOf(group.Id);
            var body = count > 0
                ? $"「{group.Name}」里的 {count} 个点键会一起删掉。"
                : $"「{group.Name}」是空的，直接删掉。";
            if (!_context.Confirm("删除分组", body, "删除")) return;

            _context.Data.DeleteClickGroup(group);
            _context.Data.Save();

            if (_groupId == group.Id)
            {
                _editMode = false;
                _groupId = ClickGroupDefaults.DefaultId;
                _context.Data.Settings.ClickerGroupId = _groupId;
                _context.Data.Save();
            }

            Reload();
            UpdateHintText();
            _context.Toast(count > 0 ? $"已删除分组「{group.Name}」和它的 {count} 个点键" : $"已删除分组「{group.Name}」");
        };
        menu.Items.Add(remove);

        return menu;
    }

    // ---------------------------------------------------------------- 新建 / 重命名分组的行内输入条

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

        double top = GroupBar.ActualHeight > 0 ? GroupBar.ActualHeight + 2 : 40;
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
                var created = _context.Data.AddClickGroup(value);
                _context.Data.Save();
                _editMode = false;
                _selected.Clear();
                _groupId = created.Id;
                _context.Data.Settings.ClickerGroupId = _groupId;
                _context.Data.Save();
                Reload();
                UpdateHintText();
                _context.Toast($"已新建分组「{value}」，并切过去");
            }
            else
            {
                _context.Data.RenameClickGroup(group, value);
                _context.Data.Save();
                BuildChips();
                UpdateHintText();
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

    private void RenderTabs()
    {
        TabBar.Children.Clear();

        AddTab("points", "点键", _points.Count);
        AddTab("scripts", "脚本", _scripts.Count);
        AddTab("macros", "宏", _macros.Count);
    }

    private void AddTab(string key, string text, int count)
    {
        bool on = _tab == key;

        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = text, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(new Border
        {
            Margin = new Thickness(4, 0, 0, 0),
            Padding = new Thickness(4, 0, 4, 0),
            CornerRadius = new CornerRadius(7),
            MinHeight = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Background = on ? Theme.Res("PrimaryBrush") : Theme.Res("SoftBgBrush"),
            Child = new TextBlock
            {
                Text = count.ToString(),
                FontSize = 9,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = on ? Brushes.White : Theme.Res("SubTextBrush")
            }
        });

        var button = new Button
        {
            Content = panel,
            Style = (Style)FindResource("ChipButton"),
            Height = 24,
            Padding = new Thickness(9, 0, 9, 0),
            Margin = new Thickness(0, 0, 4, 0),
            FontSize = 11.5,
            Tag = key
        };

        if (on)
        {
            button.Background = Theme.Res("PrimaryWeakBrush");
            button.BorderBrush = Theme.Res("PrimaryBrush");
            button.Foreground = Theme.Res("PrimaryBrush");
        }

        button.Click += (_, _) => SwitchTab(key);
        TabBar.Children.Add(button);
    }

    private void SwitchTab(string tab)
    {
        if (_tab == tab) return;
        _tab = tab;
        _editMode = false;
        _selected.Clear();
        RenderAll();
        UpdateHintText();
    }

    /// <summary>按当前页签与状态重写提示行（保存设置、改总开关后也要刷一遍）。</summary>
    private void UpdateHintText()
    {
        if (_tab == "points")
        {
            var groupName = _context.Data.GetClickGroup(_groupId).Name;
            HintText.Text = _editMode
                ? $"已选 {_selected.Count} 项 · 屏幕上拖动模拟键可改坐标"
                : _context.Data.Settings.ClickerEnabled
                    ? $"「{groupName}」组生效 · 按键即点击，点完光标归位 · {StopKeyText} 急停"
                    : "总开关已关闭，按键不触发";
            return;
        }

        HintText.Text = _tab == "scripts"
            ? $"按列表顺序执行，可循环 · {StopKeyText} 急停"
            : "F9 开始 / 结束录制，F10 结束录制 · 不录鼠标轨迹";
    }

    // ================================================================ 绘制（点键）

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

        int rows = Math.Max(1, (_points.Count + Columns - 1) / Columns);
        for (int r = 0; r < rows; r++)
        {
            TileGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (int i = 0; i < _points.Count; i++)
        {
            var tile = BuildTile(_points[i]);
            Grid.SetColumn(tile, i % Columns);
            Grid.SetRow(tile, i / Columns);
            TileGrid.Children.Add(tile);
        }

        EmptyHint.Visibility = _points.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        MasterLabel.Foreground = _context.Data.Settings.ClickerEnabled
            ? (Brush)FindResource("PrimaryBrush")
            : (Brush)FindResource("SubTextBrush");

        UpdateHintText();
        UpdateFloatBar();
    }

    private FrameworkElement BuildTile(ClickPoint point)
    {
        bool usable = point.Enabled && _context.Data.Settings.ClickerEnabled;

        var cap = new Border
        {
            Width = CapSize,
            Height = CapSize,
            CornerRadius = new CornerRadius(14),
            Background = Theme.Res("CardBg"),
            BorderBrush = Theme.Res("SoftBorderBrush"),
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect
            {
                BlurRadius = 9,
                ShadowDepth = 3,
                Direction = 270,
                Opacity = 0.12,
                Color = Color.FromRgb(23, 28, 38)
            }
        };

        var keyText = new TextBlock
        {
            Text = string.IsNullOrEmpty(point.Key) ? "—" : point.Key,
            FontSize = KeyFontSize(point.Key),
            FontWeight = FontWeights.SemiBold,
            FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Theme.Res("TextBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = CapSize - 8
        };
        cap.Child = keyText;

        var name = new TextBlock
        {
            Text = string.IsNullOrEmpty(point.Name) ? "未命名" : point.Name,
            FontSize = 11,
            LineHeight = 13.75,
            MaxWidth = 70,
            MaxHeight = 28,
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Theme.Res("TextBrush")
        };

        var xy = new TextBlock
        {
            Text = $"{point.X}, {point.Y}",
            FontSize = 9.5,
            Margin = new Thickness(0, 3, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            FontFamily = new FontFamily("Consolas"),
            Foreground = Theme.Res("SubTextBrush")
        };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Top };
        stack.Children.Add(cap);
        stack.Children.Add(name);
        stack.Children.Add(xy);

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
            Margin = new Thickness(-3, -3, 0, 0),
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

        if (_selected.Contains(point.Id))
        {
            check.Background = Theme.Res("PrimaryBrush");
            check.BorderBrush = Theme.Res("PrimaryBrush");
            tick.Visibility = Visibility.Visible;
        }

        var host = new Grid();
        host.Children.Add(stack);
        host.Children.Add(check);

        var tile = new Border
        {
            Child = host,
            Margin = new Thickness(3, 7, 3, 7),
            Padding = new Thickness(3, 6, 3, 4),
            CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent,
            Cursor = _editMode ? Cursors.Hand : Cursors.Arrow,
            Tag = point,
            ToolTip = BuildTip(point)
        };

        if (!usable)
        {
            cap.Opacity = 0.42;
            keyText.Foreground = Theme.Res("SubTextBrush");
            name.Foreground = Theme.Res("SubTextBrush");
        }

        tile.MouseEnter += (_, _) => tile.Background = Theme.Res("HoverBrush");
        tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
        tile.ContextMenu = BuildMenu(point);

        return tile;
    }

    private static double KeyFontSize(string? key)
    {
        int length = key?.Length ?? 0;
        if (length <= 2) return 17;
        if (length <= 4) return 13;
        return 11;
    }

    private static string BuildTip(ClickPoint point)
    {
        var tip = $"{point.Name}\n{point.ButtonText} ×{point.Count} · 间隔 {point.IntervalMs}ms\n坐标 {point.X}, {point.Y}";
        if (!string.IsNullOrWhiteSpace(point.Key)) tip += $"\n触发键：{point.Key}";
        if (!string.IsNullOrWhiteSpace(point.Note)) tip += $"\n备注：{point.Note}";
        if (!point.Enabled) tip += "\n（已停用）";
        return tip;
    }

    private ContextMenu BuildMenu(ClickPoint point)
    {
        var menu = new ContextMenu();

        var edit = new MenuItem { Header = "编辑" };
        edit.Click += (_, _) => ShowDialog(point);
        menu.Items.Add(edit);

        var fire = new MenuItem { Header = "立即点一次" };
        fire.Click += (_, _) => Fire(point);
        menu.Items.Add(fire);

        var copy = new MenuItem { Header = "复制坐标" };
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText($"{point.X}, {point.Y}"); } catch { /* 忽略 */ }
            _context.Toast($"已复制 {point.X}, {point.Y}");
        };
        menu.Items.Add(copy);

        var dup = new MenuItem { Header = "复制一条" };
        dup.Click += (_, _) =>
        {
            _context.Data.ClickPoints.Add(new ClickPoint
            {
                GroupId = point.GroupId,
                Name = point.Name + " 副本",
                Key = string.Empty,
                X = point.X,
                Y = point.Y,
                Button = point.Button,
                Count = point.Count,
                IntervalMs = point.IntervalMs,
                Note = point.Note,
                Enabled = point.Enabled
            });
            _context.Data.Save();
            Reload();
            _context.Toast("已复制一条，记得给它设触发键");
        };
        menu.Items.Add(dup);

        var others = _context.Data.ClickGroups.Where(g => g.Id != point.GroupId).ToList();
        if (others.Count > 0)
        {
            var move = new MenuItem { Header = "移到分组" };
            foreach (var group in others)
            {
                var item = new MenuItem { Header = group.Name };
                item.Click += (_, _) =>
                {
                    _context.Data.MoveClickPoint(point, group.Id);
                    _context.Data.Save();
                    Reload();
                    _context.Toast($"已移到「{group.Name}」，切到那一组才生效");
                };
                move.Items.Add(item);
            }

            menu.Items.Add(move);
        }

        menu.Items.Add(new Separator());

        var toggle = new MenuItem { Header = point.Enabled ? "停用此点键" : "启用此点键" };
        toggle.Click += (_, _) =>
        {
            point.Enabled = !point.Enabled;
            _context.Data.Save();
            Reload();
            _context.Toast(point.Enabled ? "已启用" : "已停用");
        };
        menu.Items.Add(toggle);

        var remove = new MenuItem { Header = "删除" };
        remove.Click += (_, _) => RemovePoints(new List<ClickPoint> { point });
        menu.Items.Add(remove);

        return menu;
    }

    // ================================================================ 鼠标（点键方格）

    private void TileGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;

        var tile = TileAt(e.OriginalSource as DependencyObject);
        if (tile?.Tag is not ClickPoint point) return;

        _pressPoint = point;
        _pressPos = e.GetPosition(TileGrid);
        _draggedTile = tile;
    }

    private void TileGrid_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressPoint == null || e.LeftButton != MouseButtonState.Pressed) return;
        if (_editMode) return;

        var pos = e.GetPosition(TileGrid);
        if (!_dragging)
        {
            if (Math.Abs(pos.Y - _pressPos.Y) < DragThreshold &&
                Math.Abs(pos.X - _pressPos.X) < DragThreshold) return;

            _dragging = true;
            if (_draggedTile != null) _draggedTile.Opacity = 0.35;
            Mouse.OverrideCursor = Cursors.SizeAll;
            TileGrid.CaptureMouse();
        }

        var target = TileAt(pos);
        if (target?.Tag is not ClickPoint over) return;

        int from = _points.IndexOf(_pressPoint);
        int to = _points.IndexOf(over);
        if (from < 0 || to < 0 || from == to) return;

        _points.RemoveAt(from);
        _points.Insert(to, _pressPoint);
        Render();

        _draggedTile = TileGrid.Children.OfType<FrameworkElement>()
            .FirstOrDefault(t => ReferenceEquals(t.Tag, _pressPoint));
        if (_draggedTile != null) _draggedTile.Opacity = 0.35;

        e.Handled = true;
    }

    private void TileGrid_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var point = _pressPoint;
        bool dragged = _dragging;

        if (TileGrid.IsMouseCaptured) TileGrid.ReleaseMouseCapture();
        Mouse.OverrideCursor = null;

        if (_draggedTile != null) _draggedTile.Opacity = 1;
        _dragging = false;
        _pressPoint = null;
        _draggedTile = null;

        if (point == null) return;

        if (dragged)
        {
            _context.Data.ApplyClickOrder(_groupId, _points);
            _context.Data.Save();
            RefreshHooks();
            Render();
            _context.Toast("顺序已保存");
            return;
        }

        if (_editMode) ToggleSelection(point);
        else ShowDialog(point);   // 单击方格 = 打开它的编辑界面，不再顺手点一次

        e.Handled = true;
    }

    private FrameworkElement? TileAt(DependencyObject? source)
    {
        while (source != null && !ReferenceEquals(source, TileGrid))
        {
            if (source is FrameworkElement element && element.Tag is ClickPoint) return element;
            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }

    private FrameworkElement? TileAt(Point position)
    {
        return TileGrid.Children.OfType<FrameworkElement>().FirstOrDefault(t =>
        {
            try
            {
                var origin = t.TranslatePoint(new Point(0, 0), TileGrid);
                return new Rect(origin, t.RenderSize).Contains(position);
            }
            catch
            {
                return false;
            }
        });
    }

    /// <summary>真按一次这个点键（会移动真实光标，点完按设置归位）。</summary>
    private void Fire(ClickPoint point)
    {
        if (!point.Enabled)
        {
            _context.Toast("这个点键已停用");
            return;
        }

        if (!_context.Data.Settings.ClickerEnabled)
        {
            _context.Toast("总开关已关闭，先打开总开关");
            return;
        }

        var settings = _context.Data.Settings;
        MouseSim.ClickAt(point.X, point.Y, point.Button, point.Count, point.IntervalMs,
            settings.ClickerDelayMs, settings.ClickerRestoreCursor);
        _context.Toast($"已点击「{point.Name}」({point.X}, {point.Y})");
    }

    // ================================================================ 编辑态（点键）

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        _editMode = true;
        _selected.Clear();
        RefreshHooks();
        RenderAll();
        _context.Toast("编辑模式：屏幕上的模拟键可以拖了");
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        _editMode = false;
        _selected.Clear();
        RefreshHooks();
        RenderAll();
        _context.Toast("已退出编辑，模拟键不再拦住点击");
    }

    private void ToggleSelection(ClickPoint point)
    {
        if (!_selected.Remove(point.Id)) _selected.Add(point.Id);
        RenderAll();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_selected.Count == _points.Count) _selected.Clear();
        else foreach (var point in _points) _selected.Add(point.Id);

        RenderAll();
    }

    private void DeleteSelected_Click(object sender, RoutedEventArgs e)
    {
        var targets = _points.Where(p => _selected.Contains(p.Id)).ToList();
        if (targets.Count == 0)
        {
            _context.Toast("先勾选要删除的点键");
            return;
        }

        RemovePoints(targets);
    }

    private void RemovePoints(List<ClickPoint> targets)
    {
        if (!_context.Confirm("删除点键", $"确定删除 {targets.Count} 个点键？", "删除")) return;

        foreach (var point in targets)
        {
            _selected.Remove(point.Id);
            _context.Data.RemoveClickPoint(point);
        }

        _context.Data.Save();
        _context.Toast($"已删除 {targets.Count} 个点键");
        Reload();
    }

    private void EditOne_Click(object sender, RoutedEventArgs e)
    {
        var point = _points.FirstOrDefault(p => _selected.Contains(p.Id));
        if (point == null)
        {
            _context.Toast("先勾选一个方格");
            return;
        }

        ShowDialog(point);
    }

    private void Add_Click(object sender, RoutedEventArgs e) => ShowDialog(null);

    private void UpdateFooter()
    {
        bool pointsTab = _tab == "points";
        bool scriptsTab = _tab == "scripts";
        bool macrosTab = _tab == "macros";

        NormalFooter.Visibility = pointsTab && !_editMode ? Visibility.Visible : Visibility.Collapsed;
        EditFooter.Visibility = pointsTab && _editMode ? Visibility.Visible : Visibility.Collapsed;
        ScriptsFooter.Visibility = scriptsTab ? Visibility.Visible : Visibility.Collapsed;
        MacrosFooter.Visibility = macrosTab ? Visibility.Visible : Visibility.Collapsed;

        CountText.Text = $"共 {_points.Count} 个点键";

        if (pointsTab && _editMode)
        {
            EditCountText.Text = _selected.Count == 0 ? "未选择" : $"已选 {_selected.Count} / {_points.Count}";
            DeleteButtonLabel.Text = _selected.Count > 0 ? $"删除({_selected.Count})" : "删除";
            EditOneButton.Visibility = _selected.Count == 1 ? Visibility.Visible : Visibility.Collapsed;
            SelectAllButton.Content = _selected.Count == _points.Count && _points.Count > 0 ? "取消全选" : "全选";
        }

        if (scriptsTab)
        {
            var script = CurrentScript;
            ScriptSummaryText.Text = script == null
                ? "还没有脚本"
                : $"{script.Steps.Count} 步 · {(script.Infinite ? "无限循环" : $"循环 {Math.Max(1, script.LoopCount)} 次")}";
            RunScriptButton.IsEnabled = script != null && script.Steps.Count > 0;
            StopScriptButton.IsEnabled = ScriptRunner.Instance.IsRunning;
        }

        if (macrosTab)
        {
            MacroSummaryText.Text = _recording
                ? "录制中…"
                : $"共 {_macros.Count} 个宏 · 不录鼠标轨迹";
            RecButton.Content = _recording ? "■ 结束录制 F9" : "⏺ 录制 F9";
            StopRecButton.IsEnabled = _recording;
        }
    }

    // ================================================================ 编辑弹层（点键）

    private void ShowDialog(ClickPoint? point)
    {
        _editing = point;
        DialogTitle.Text = point == null ? "新建点键" : "编辑点键";
        NameBox.Text = point?.Name ?? string.Empty;
        KeyBox.Text = point?.Key ?? string.Empty;

        // 编辑：按点键原坐标；新建：先占位，弹层布局后把草稿键帽摆到坐标行右侧（红框处），免得落在鼠标位置被弹层盖住
        var start = point == null ? (0, 0) : (point.X, point.Y);
        XBox.Text = start.Item1.ToString();
        YBox.Text = start.Item2.ToString();
        CountBox.Text = (point?.Count ?? 1).ToString();
        IntervalBox.Text = (point?.IntervalMs ?? 80).ToString();
        NoteBox.Text = point?.Note ?? string.Empty;
        EnabledBox.IsChecked = point?.Enabled ?? true;

        ButtonBox.SelectedIndex = point?.Button switch
        {
            "right" => 1,
            "middle" => 2,
            "double" => 3,
            _ => 0
        };

        _capturingKey = false;
        KeyLabel.Text = "按键";
        FillGroupBox(point?.GroupId ?? _groupId);
        DialogLayer.Visibility = Visibility.Visible;

        // 弹层一开，屏幕上就多一颗可直接拖的键帽
        RefreshHooks();

        if (point == null)
        {
            // 布局完成后取 YBox 右侧的屏幕锚点，把草稿键帽中心摆在那儿（红框处），再由用户拖到目标点
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var anchor = YBox.PointToScreen(new Point(YBox.ActualWidth, YBox.ActualHeight / 2));
                int x = (int)Math.Round(anchor.X) + 10;
                int y = (int)Math.Round(anchor.Y);

                _syncingDialog = true;
                XBox.Text = x.ToString();
                YBox.Text = y.ToString();
                _syncingDialog = false;

                FloatingKeys.ShowDraft(KeyBox.Text, x, y, OnDraftMoved);
            }), DispatcherPriority.Loaded);
        }
        else
        {
            FloatingKeys.ShowDraft(KeyBox.Text, start.Item1, start.Item2, OnDraftMoved);
        }

        NameBox.Focus();
    }

    private void HideDialog()
    {
        _editing = null;
        _capturingKey = false;
        DialogLayer.Visibility = Visibility.Collapsed;
        FloatingKeys.HideDraft();
        RefreshHooks();
    }

    /// <summary>编辑弹层里的「所属分组」下拉。</summary>
    private void FillGroupBox(string groupId)
    {
        GroupBox.Items.Clear();
        int selectedIndex = 0;

        foreach (var group in _context.Data.ClickGroups)
        {
            var item = new ComboBoxItem { Content = group.Name, Tag = group.Id };
            if (group.Id == groupId) selectedIndex = GroupBox.Items.Count;
            GroupBox.Items.Add(item);
        }

        if (GroupBox.Items.Count == 0) return;
        GroupBox.SelectedIndex = Math.Clamp(selectedIndex, 0, GroupBox.Items.Count - 1);
    }

    /// <summary>弹层里改了键名：草稿键帽跟着改。</summary>
    private void KeyBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (DialogLayer.Visibility != Visibility.Visible) return;
        FloatingKeys.UpdateDraft(KeyBox.Text, null, null);
    }

    /// <summary>弹层里手改坐标：草稿键帽挪过去。</summary>
    private void XYBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncingDialog || DialogLayer.Visibility != Visibility.Visible) return;
        if (!int.TryParse(XBox.Text.Trim(), out int x)) return;
        if (!int.TryParse(YBox.Text.Trim(), out int y)) return;
        FloatingKeys.UpdateDraft(null, x, y);
    }

    private void DialogCancel_Click(object sender, RoutedEventArgs e) => HideDialog();

    private void DialogMask_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => HideDialog();

    private void DialogSave_Click(object sender, RoutedEventArgs e)
    {
        var key = KeyBox.Text.Trim();
        if (key.Length == 0)
        {
            _context.Toast("先设一个触发键");
            KeyBox.Focus();
            return;
        }

        if (!HotkeySpec.TryParse(key, out _))
        {
            _context.Toast("这个键认不出来，试试 J / F1 / Ctrl+3 / X1");
            KeyBox.Focus();
            return;
        }

        var pickedGroup = (GroupBox.SelectedItem as ComboBoxItem)?.Tag as string ?? _groupId;

        var duplicate = _context.Data.FindByKey(key, pickedGroup, _editing?.Id);
        if (duplicate != null)
        {
            _context.Toast($"「{key}」在「{_context.Data.GetClickGroup(pickedGroup).Name}」组里已经被「{duplicate.Name}」占用");
            KeyBox.Focus();
            return;
        }

        int.TryParse(XBox.Text.Trim(), out int x);
        int.TryParse(YBox.Text.Trim(), out int y);
        int.TryParse(CountBox.Text.Trim(), out int count);
        int.TryParse(IntervalBox.Text.Trim(), out int interval);

        var button = (ButtonBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "left";
        var target = _editing ?? _context.Data.AddClickPoint(pickedGroup);

        target.Name = NameBox.Text.Trim().Length == 0 ? key : NameBox.Text.Trim();
        target.Key = key;
        target.X = x;
        target.Y = y;
        target.Button = button;
        target.Count = Math.Clamp(count, 1, 99);
        target.IntervalMs = Math.Clamp(interval, 10, 5000);
        target.Note = NoteBox.Text.Trim();
        target.Enabled = EnabledBox.IsChecked == true;
        _context.Data.MoveClickPoint(target, pickedGroup);

        _context.Data.Save();
        HideDialog();
        Reload();

        _context.Toast(pickedGroup == _groupId
            ? "已保存，按 " + key + " 就能点了"
            : $"已保存到「{_context.Data.GetClickGroup(pickedGroup).Name}」组，切过去才生效");
    }

    // ================================================================ 触发键捕获

    private void KeyCapture_Click(object sender, RoutedEventArgs e)
    {
        _capturingKey = true;
        KeyLabel.Text = "请按键…";
        KeyBox.Text = string.Empty;
        KeyBox.Focus();
    }

    private void Root_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_capturingStopKey)
        {
            e.Handled = true;
            if (!TryReadKeyText(e, out var stopText)) return;

            StopKeyBox.Text = stopText;
            _capturingStopKey = false;
            StopKeyLabel.Text = "按键";
            return;
        }

        if (!_capturingKey) return;

        if (!TryReadKeyText(e, out var text))
        {
            e.Handled = true;
            return;
        }

        KeyBox.Text = text;
        _capturingKey = false;
        KeyLabel.Text = "按键";
        e.Handled = true;
    }

    /// <summary>把按键事件读成 J / F1 / Ctrl+3 这样的文本；只按住修饰键时返回 false。</summary>
    private static bool TryReadKeyText(KeyEventArgs e, out string text)
    {
        text = string.Empty;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None)
        {
            return false;
        }

        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return false;

        var result = string.Empty;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) result += "Ctrl+";
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) result += "Alt+";
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) result += "Shift+";
        result += HotkeySpec.KeyText(vk);

        text = result;
        return true;
    }

    // ================================================================ 设置弹层

    private void Settings_Click(object sender, RoutedEventArgs e) => ShowSettings();

    private void ShowSettings()
    {
        var s = _context.Data.Settings;

        StopKeyBox.Text = string.IsNullOrWhiteSpace(s.ClickerStopKey) ? "F12" : s.ClickerStopKey;
        AllowSingleKeyBox.IsChecked = s.ClickerAllowSingleKey;
        ShowEffectBox.IsChecked = s.ClickerShowClickEffect;
        ShowFloatBox.IsChecked = s.ClickerShowFloatKeys;
        FloatOpacitySlider.Value = Math.Round(Math.Clamp(s.ClickerFloatOpacity <= 0 ? 1 : s.ClickerFloatOpacity, 0.3, 1) * 100);
        FloatOpacityText.Text = $"{FloatOpacitySlider.Value:0}%";
        RestoreCursorBox.IsChecked = s.ClickerRestoreCursor;
        DelayBox.Text = s.ClickerDelayMs.ToString();

        _capturingStopKey = false;
        StopKeyLabel.Text = "按键";
        SettingsLayer.Visibility = Visibility.Visible;
    }

    private void HideSettings()
    {
        _capturingStopKey = false;
        StopKeyLabel.Text = "按键";
        SettingsLayer.Visibility = Visibility.Collapsed;
    }

    private void SettingsCancel_Click(object sender, RoutedEventArgs e)
    {
        // 取消时把实时预览过的透明度退回已保存的值
        FloatingKeys.SetOpacity(_context.Data.Settings.ClickerFloatOpacity);
        HideSettings();
    }

    /// <summary>拖动透明度滑块：立刻预览在屏幕上的键帽上，并刷新百分比文字。</summary>
    private void FloatOpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (FloatOpacityText == null) return;

        double value = Math.Clamp(e.NewValue / 100.0, 0.3, 1.0);
        FloatOpacityText.Text = $"{e.NewValue:0}%";
        FloatingKeys.SetOpacity(value);
    }

    private void SettingsMask_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        FloatingKeys.SetOpacity(_context.Data.Settings.ClickerFloatOpacity);
        HideSettings();
    }

    private void StopKeyCapture_Click(object sender, RoutedEventArgs e)
    {
        _capturingStopKey = true;
        StopKeyLabel.Text = "请按键…";
        StopKeyBox.Text = string.Empty;
        StopKeyBox.Focus();
    }

    private void SettingsSave_Click(object sender, RoutedEventArgs e)
    {
        var stopKey = StopKeyBox.Text.Trim();

        if (stopKey.Length == 0)
        {
            _context.Toast("先设一个急停键");
            return;
        }

        if (!HotkeySpec.TryParse(stopKey, out var spec) || !spec.IsValid || spec.IsMouse)
        {
            _context.Toast("急停键要键盘键，比如 F12 / Ctrl+F12 / Esc");
            return;
        }

        if (stopKey is "F9" or "F10")
        {
            _context.Toast("F9 / F10 是录制键，急停请换一个");
            return;
        }

        int.TryParse(DelayBox.Text.Trim(), out int delay);

        var clash = _points.FirstOrDefault(p => p.Enabled
            && string.Equals(p.Key, stopKey, StringComparison.OrdinalIgnoreCase));
        if (clash != null)
        {
            _context.Toast($"「{stopKey}」已经是点键「{clash.Name}」的触发键，急停会盖住它，请换一个");
            return;
        }

        var s = _context.Data.Settings;
        s.ClickerStopKey = stopKey;
        s.ClickerAllowSingleKey = AllowSingleKeyBox.IsChecked == true;
        s.ClickerShowClickEffect = ShowEffectBox.IsChecked == true;
        s.ClickerShowFloatKeys = ShowFloatBox.IsChecked == true;
        s.ClickerFloatOpacity = Math.Clamp(FloatOpacitySlider.Value / 100.0, 0.3, 1.0);
        s.ClickerRestoreCursor = RestoreCursorBox.IsChecked == true;
        s.ClickerDelayMs = Math.Clamp(delay, 0, 2000);
        _context.Data.Save();

        RefreshHooks();
        UpdateHintText();
        UpdateFloatBar();
        HideSettings();
        _context.Toast($"设置已保存，急停键是 {stopKey}");
    }

    private void AdminRestart_Click(object sender, RoutedEventArgs e)
    {
        if (!_context.Confirm("以管理员身份重启", "将以管理员身份重新启动 EasyTool，当前窗口会关闭。继续？", "重启")) return;

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            _context.Toast("拿不到程序路径，请手动右键管理员运行");
            return;
        }

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(exe)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory
            };

            // 先放开单实例锁，否则新进程会被当成重复实例直接退出
            (Application.Current as App)?.ReleaseInstanceLock();

            System.Diagnostics.Process.Start(psi);
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            _context.Toast("提权被取消或失败：" + ex.Message);
        }
    }

    // ================================================================ 脚本页

    private ClickScript? CurrentScript =>
        _scripts.Count == 0 ? null : _scripts[Math.Clamp(_curScript, 0, _scripts.Count - 1)];

    private void RenderScripts()
    {
        ScriptPanel.Children.Clear();

        var script = CurrentScript;

        // ---- 顶部：选脚本 + 新建 / 重命名 / 删除 ----
        var top = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pick = new ComboBox { Height = 28, FontSize = 11.5, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var s in _scripts) pick.Items.Add(s.Name);
        if (_scripts.Count > 0) pick.SelectedIndex = Math.Clamp(_curScript, 0, _scripts.Count - 1);
        pick.SelectionChanged += (_, _) =>
        {
            if (pick.SelectedIndex < 0) return;
            _curScript = pick.SelectedIndex;
            RenderScripts();
            UpdateFooter();
        };
        Grid.SetColumn(pick, 0);
        top.Children.Add(pick);

        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        tools.Children.Add(SmallButton("＋", "新建脚本", NewScript));
        tools.Children.Add(SmallButton("✎", "重命名脚本", RenameScript));
        tools.Children.Add(SmallButton("🗑", "删除脚本", DeleteScript, "trash"));
        Grid.SetColumn(tools, 1);
        top.Children.Add(tools);

        ScriptPanel.Children.Add(top);

        if (script == null)
        {
            ScriptPanel.Children.Add(new TextBlock
            {
                Text = "还没有脚本，点右上「＋」新建一个",
                FontSize = 11.5,
                Margin = new Thickness(2, 12, 2, 12),
                Foreground = Theme.Res("SubTextBrush"),
                TextWrapping = TextWrapping.Wrap
            });
            UpdateFooter();
            return;
        }

        // ---- 步骤标题行 ----
        var stepHead = new Grid { Margin = new Thickness(2, 2, 2, 6) };
        stepHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        stepHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        stepHead.Children.Add(new TextBlock
        {
            Text = $"步骤（{script.Steps.Count}）",
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Theme.Res("SubTextBrush")
        });

        var addStep = new Button
        {
            Content = "＋ 加一步",
            Style = (Style)FindResource("GhostButton"),
            Height = 24,
            Padding = new Thickness(8, 0, 8, 0),
            FontSize = 11
        };
        addStep.Click += (_, _) => ShowStepDialog(-1);
        Grid.SetColumn(addStep, 1);
        stepHead.Children.Add(addStep);

        ScriptPanel.Children.Add(stepHead);

        // ---- 步骤列表 ----
        if (script.Steps.Count == 0)
        {
            ScriptPanel.Children.Add(new TextBlock
            {
                Text = "还没有步骤，点「＋ 加一步」，点某一行可以再编辑它",
                FontSize = 11,
                Margin = new Thickness(2, 4, 2, 10),
                Foreground = Theme.Res("SubTextBrush"),
                TextWrapping = TextWrapping.Wrap
            });
        }

        for (int i = 0; i < script.Steps.Count; i++)
        {
            ScriptPanel.Children.Add(BuildStepRow(script, i));
        }

        // ---- 循环设置 ----
        ScriptPanel.Children.Add(BuildScriptSettings(script));

        UpdateFooter();
    }

    private FrameworkElement BuildStepRow(ClickScript script, int index)
    {
        var step = script.Steps[index];
        bool running = index == _runningStep;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var number = new TextBlock
        {
            Text = (index + 1).ToString(),
            FontSize = 10.5,
            FontFamily = new FontFamily("Consolas"),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Theme.Res("SubTextBrush")
        };
        Grid.SetColumn(number, 0);
        grid.Children.Add(number);

        var tagBorder = new Border
        {
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(5, 1, 5, 1),
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Background = Theme.Res("SoftBgBrush"),
            Child = new TextBlock
            {
                Text = step.TagText,
                FontSize = 9.5,
                Foreground = Theme.Res("SoftTextBrush")
            }
        };
        Grid.SetColumn(tagBorder, 1);
        grid.Children.Add(tagBorder);

        var body = new TextBlock
        {
            Text = step.Describe(_points),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Theme.Res("TextBrush")
        };
        Grid.SetColumn(body, 2);
        grid.Children.Add(body);

        var ops = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        ops.Children.Add(IconButton("▲", "上移", () => MoveStep(script, index, -1)));
        ops.Children.Add(IconButton("▼", "下移", () => MoveStep(script, index, 1)));
        ops.Children.Add(IconButton("✕", "删除", () => DeleteStep(script, index)));
        Grid.SetColumn(ops, 3);
        grid.Children.Add(ops);

        var row = new Border
        {
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 0, 4),
            Padding = new Thickness(8, 7, 6, 7),
            Background = running ? Theme.Res("PrimaryWeakBrush") : Theme.Res("CardBg"),
            BorderBrush = running ? Theme.Res("PrimaryBrush") : Theme.Res("SoftBorderBrush"),
            BorderThickness = new Thickness(1),
            Child = grid,
            Cursor = Cursors.Hand
        };

        row.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject src && InsideButton(src)) return;
            ShowStepDialog(index);
        };

        return row;
    }

    private static bool InsideButton(DependencyObject source)
    {
        while (source != null)
        {
            if (source is Button) return true;
            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private Button IconButton(string text, string tip, Action action)
    {
        var button = new Button
        {
            Content = text,
            Style = (Style)FindResource("GhostButton"),
            Height = 20,
            Width = 20,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 0, 0),
            FontSize = 9.5,
            ToolTip = tip
        };
        button.Click += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        return button;
    }

    private Button SmallButton(string text, string tip, Action action, string? iconName = null)
    {
        var button = new Button
        {
            Content = iconName != null ? AppIcons.ButtonContent(iconName, string.Empty, 13) : text,
            Style = (Style)FindResource("GhostButton"),
            Height = 28,
            MinWidth = 30,
            Padding = new Thickness(6, 0, 6, 0),
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = 11,
            ToolTip = tip
        };
        button.Click += (_, _) => action();
        return button;
    }

    private FrameworkElement BuildScriptSettings(ClickScript script)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 12),
            Margin = new Thickness(0, 10, 0, 0),
            Background = Theme.Res("CardBg"),
            BorderBrush = Theme.Res("SoftBorderBrush"),
            BorderThickness = new Thickness(1)
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "循环设置",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Res("TextBrush"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        // 次数 + 无限循环
        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        row1.Children.Add(FieldLabel("次数", 34));
        var loopBox = NumBox(script.LoopCount.ToString(), 52);
        loopBox.LostFocus += (_, _) =>
        {
            int.TryParse(loopBox.Text.Trim(), out int v);
            script.LoopCount = Math.Clamp(v <= 0 ? 1 : v, 1, 99999);
            loopBox.Text = script.LoopCount.ToString();
            _context.Data.Save();
            UpdateFooter();
        };
        row1.Children.Add(loopBox);
        row1.Children.Add(FieldLabel("次", 18, 4));

        var infinite = new CheckBox
        {
            Content = "无限循环",
            FontSize = 11,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Theme.Res("TextBrush"),
            IsChecked = script.Infinite
        };
        infinite.Checked += (_, _) => { script.Infinite = true; _context.Data.Save(); UpdateFooter(); };
        infinite.Unchecked += (_, _) => { script.Infinite = false; _context.Data.Save(); UpdateFooter(); };
        row1.Children.Add(infinite);
        stack.Children.Add(row1);

        // 轮间隔
        var row2 = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        row2.Children.Add(FieldLabel("轮间隔", 44));
        var delayBox = NumBox(script.RoundDelayMs.ToString(), 62);
        delayBox.LostFocus += (_, _) =>
        {
            int.TryParse(delayBox.Text.Trim(), out int v);
            script.RoundDelayMs = Math.Clamp(v, 0, 600000);
            delayBox.Text = script.RoundDelayMs.ToString();
            _context.Data.Save();
        };
        row2.Children.Add(delayBox);
        row2.Children.Add(FieldLabel("ms", 24, 4));
        stack.Children.Add(row2);

        // 抖动
        var row3 = new StackPanel { Orientation = Orientation.Horizontal };
        row3.Children.Add(FieldLabel("坐标抖动", 56));
        var jitterBox = NumBox(script.JitterPx.ToString(), 46);
        jitterBox.LostFocus += (_, _) =>
        {
            int.TryParse(jitterBox.Text.Trim(), out int v);
            script.JitterPx = Math.Clamp(v, 0, 100);
            jitterBox.Text = script.JitterPx.ToString();
            _context.Data.Save();
        };
        row3.Children.Add(jitterBox);
        row3.Children.Add(FieldLabel("px", 24, 4));

        row3.Children.Add(FieldLabel("间隔抖动", 60, 10));
        var percentBox = NumBox(script.JitterPercent.ToString(), 46);
        percentBox.LostFocus += (_, _) =>
        {
            int.TryParse(percentBox.Text.Trim(), out int v);
            script.JitterPercent = Math.Clamp(v, 0, 50);
            percentBox.Text = script.JitterPercent.ToString();
            _context.Data.Save();
        };
        row3.Children.Add(percentBox);
        row3.Children.Add(FieldLabel("%", 20, 4));
        stack.Children.Add(row3);

        stack.Children.Add(new TextBlock
        {
            Text = "抖动让节奏不那么机械，降低被识别概率",
            FontSize = 10,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = Theme.Res("SubTextBrush"),
            TextWrapping = TextWrapping.Wrap
        });

        card.Child = stack;
        return card;
    }

    private static TextBlock FieldLabel(string text, double width, double leftMargin = 0) => new()
    {
        Text = text,
        Width = width,
        Margin = new Thickness(leftMargin, 0, 4, 0),
        FontSize = 11,
        VerticalAlignment = VerticalAlignment.Center,
        Foreground = Theme.Res("SubTextBrush")
    };

    private TextBox NumBox(string text, double width) => new()
    {
        Text = text,
        Width = width,
        Height = 26,
        Style = (Style)FindResource("EditBox"),
        TextAlignment = TextAlignment.Center,
        FontSize = 11,
        Padding = new Thickness(4, 0, 4, 0),
        VerticalContentAlignment = VerticalAlignment.Center
    };

    // ---- 脚本操作 ----

    private void NewScript()
    {
        var name = _context.Prompt("新建脚本", "脚本 " + (_scripts.Count + 1));
        if (string.IsNullOrWhiteSpace(name)) return;

        var script = _context.Data.AddClickScript(name.Trim());
        _context.Data.Save();
        _scripts = _context.Data.ClickScriptsList();
        _curScript = _scripts.IndexOf(script);
        _context.Toast($"已新建「{script.Name}」，点「＋ 加一步」开始");
        RenderAll();
    }

    private void RenameScript()
    {
        var script = CurrentScript;
        if (script == null) return;

        var name = _context.Prompt("重命名脚本", script.Name);
        if (string.IsNullOrWhiteSpace(name)) return;

        script.Name = name.Trim();
        _context.Data.Save();
        RenderAll();
    }

    private void DeleteScript()
    {
        var script = CurrentScript;
        if (script == null) return;
        if (!_context.Confirm("删除脚本", $"确定删除「{script.Name}」？", "删除")) return;

        _context.Data.RemoveClickScript(script);
        _context.Data.Save();
        _scripts = _context.Data.ClickScriptsList();
        _curScript = Math.Max(0, _curScript - 1);
        _context.Toast("已删除");
        RenderAll();
    }

    private void MoveStep(ClickScript script, int index, int delta)
    {
        int to = index + delta;
        if (to < 0 || to >= script.Steps.Count) return;

        var step = script.Steps[index];
        script.Steps.RemoveAt(index);
        script.Steps.Insert(to, step);
        _context.Data.Save();
        RenderScripts();
    }

    private void DeleteStep(ClickScript script, int index)
    {
        if (index < 0 || index >= script.Steps.Count) return;
        script.Steps.RemoveAt(index);
        _context.Data.Save();
        RenderScripts();
        _context.Toast("已删除该步");
    }

    private void RunScript_Click(object sender, RoutedEventArgs e)
    {
        var script = CurrentScript;
        if (script == null) return;

        if (script.Steps.Count == 0)
        {
            _context.Toast("脚本里还没有步骤");
            return;
        }

        if (!_context.Data.Settings.ClickerEnabled)
        {
            _context.Toast("总开关已关闭，先打开总开关");
            return;
        }

        _runningStep = -1;
        if (!ScriptRunner.Instance.Start(script, _points))
        {
            _context.Toast("正在运行中");
            return;
        }

        UpdateFooter();
        ShowStatus($"脚本「{script.Name}」开始运行…", 0);
        RenderScripts();
    }

    private void StopScript_Click(object sender, RoutedEventArgs e)
    {
        ScriptRunner.Instance.Stop();
        _context.Toast("正在停止…");
    }

    private void OnScriptProgress(ScriptProgress progress)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _runningStep = progress.StepIndex;

            double fraction = progress.StepTotal == 0 ? 0 : (double)(progress.StepIndex + 1) / progress.StepTotal;
            ShowStatus($"第 {progress.StepIndex + 1}/{progress.StepTotal} 步 · 第 {progress.Round} 轮 · {progress.StepText}", fraction);

            if (_tab == "scripts") RenderScripts();
        }));
    }

    private void OnScriptFinished(string reason)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _runningStep = -1;
            HideStatus();
            _context.Toast("脚本" + reason);
            UpdateFooter();
            if (_tab == "scripts") RenderScripts();
        }));
    }

    // ================================================================ 步骤编辑弹层

    private void ShowStepDialog(int index)
    {
        var script = CurrentScript;
        if (script == null)
        {
            _context.Toast("先建一个脚本");
            return;
        }

        _editingStepIndex = index;
        var step = index >= 0 && index < script.Steps.Count
            ? script.Steps[index]
            : new ClickStep { Kind = StepKind.Click, DurationMs = 1000, Repeat = 2, IntervalMs = 80 };

        _editingStep = step;
        StepTitle.Text = index >= 0 ? $"编辑第 {index + 1} 步" : "新增一步";

        StepKindBox.SelectedIndex = (int)step.Kind;

        // 点键下拉：第一项是自定义坐标
        StepPointBox.Items.Clear();
        StepPointBox.Items.Add(new ComboBoxItem { Content = "自定义坐标", Tag = string.Empty });
        foreach (var point in _points)
        {
            StepPointBox.Items.Add(new ComboBoxItem
            {
                Content = $"{point.Name}（{point.X}, {point.Y}）",
                Tag = point.Id
            });
        }

        int pickIndex = 0;
        for (int i = 1; i < StepPointBox.Items.Count; i++)
        {
            if ((StepPointBox.Items[i] as ComboBoxItem)?.Tag as string == step.PointId) pickIndex = i;
        }

        StepPointBox.SelectedIndex = pickIndex;
        StepXBox.Text = step.X.ToString();
        StepYBox.Text = step.Y.ToString();
        StepCountBox.Text = Math.Max(1, step.Count).ToString();
        StepIntervalBox.Text = Math.Max(20, step.IntervalMs).ToString();
        StepDurationBox.Text = step.DurationMs.ToString();
        StepDurationMaxBox.Text = step.DurationMaxMs.ToString();
        StepKeyBox.Text = step.KeyText;
        StepKeyGapBox.Text = Math.Max(20, step.IntervalMs).ToString();
        StepRepeatBox.Text = Math.Max(2, step.Repeat).ToString();
        StepNoteBox.Text = step.Note;

        StepButtonBox.SelectedIndex = step.Button switch
        {
            "right" => 1,
            "middle" => 2,
            "double" => 3,
            _ => 0
        };

        UpdateStepPanels();
        StepDialogLayer.Visibility = Visibility.Visible;
    }

    private void UpdateStepPanels()
    {
        var kind = (StepKindBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Click";

        ClickParams.Visibility = kind == "Click" ? Visibility.Visible : Visibility.Collapsed;
        WaitParams.Visibility = kind == "Wait" ? Visibility.Visible : Visibility.Collapsed;
        KeyParams.Visibility = kind == "Key" ? Visibility.Visible : Visibility.Collapsed;
        LoopParams.Visibility = kind == "Loop" ? Visibility.Visible : Visibility.Collapsed;
        NoteParams.Visibility = kind == "Note" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void StepKind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (StepDialogLayer == null || ClickParams == null) return;
        UpdateStepPanels();
    }

    private void StepMask_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => HideStepDialog();

    private void StepCancel_Click(object sender, RoutedEventArgs e) => HideStepDialog();

    private void HideStepDialog()
    {
        _editingStep = null;
        _editingStepIndex = -1;
        StepDialogLayer.Visibility = Visibility.Collapsed;
    }

    private void StepSave_Click(object sender, RoutedEventArgs e)
    {
        var script = CurrentScript;
        if (script == null || _editingStep == null)
        {
            HideStepDialog();
            return;
        }

        var kindText = (StepKindBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "Click";
        var kind = Enum.TryParse<StepKind>(kindText, out var parsed) ? parsed : StepKind.Click;

        var step = _editingStep;
        step.Kind = kind;

        switch (kind)
        {
            case StepKind.Click:
                step.PointId = (StepPointBox.SelectedItem as ComboBoxItem)?.Tag as string;
                if (string.IsNullOrEmpty(step.PointId)) step.PointId = null;
                int.TryParse(StepXBox.Text.Trim(), out int x);
                int.TryParse(StepYBox.Text.Trim(), out int y);
                step.X = x;
                step.Y = y;
                step.Button = (StepButtonBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "left";
                int.TryParse(StepCountBox.Text.Trim(), out int count);
                int.TryParse(StepIntervalBox.Text.Trim(), out int interval);
                step.Count = Math.Clamp(count <= 0 ? 1 : count, 1, 99);
                step.IntervalMs = Math.Clamp(interval <= 0 ? 80 : interval, 20, 5000);
                break;

            case StepKind.Wait:
                int.TryParse(StepDurationBox.Text.Trim(), out int duration);
                int.TryParse(StepDurationMaxBox.Text.Trim(), out int durationMax);
                step.DurationMs = Math.Clamp(duration, 0, 3600000);
                step.DurationMaxMs = Math.Clamp(durationMax, 0, 3600000);
                if (step.DurationMaxMs > 0 && step.DurationMaxMs <= step.DurationMs) step.DurationMaxMs = 0;
                break;

            case StepKind.Key:
                var keyText = StepKeyBox.Text.Trim();
                if (keyText.Length == 0 || !HotkeySpec.TryParse(keyText, out _))
                {
                    _context.Toast("按键写不出来，试试 Ctrl+V / F5 / Enter");
                    StepKeyBox.Focus();
                    return;
                }

                step.KeyText = keyText;
                int.TryParse(StepKeyGapBox.Text.Trim(), out int gap);
                step.IntervalMs = Math.Clamp(gap <= 0 ? 80 : gap, 20, 5000);
                break;

            case StepKind.Loop:
                int.TryParse(StepRepeatBox.Text.Trim(), out int repeat);
                step.Repeat = Math.Clamp(repeat <= 1 ? 2 : repeat, 2, 9999);
                break;

            case StepKind.Note:
                step.Note = StepNoteBox.Text.Trim();
                break;
        }

        if (_editingStepIndex < 0) script.Steps.Add(step);
        else if (_editingStepIndex < script.Steps.Count) script.Steps[_editingStepIndex] = step;

        _context.Data.Save();
        HideStepDialog();
        RenderScripts();
        _context.Toast("步骤已保存");
    }

    private void StepGrab_Click(object sender, RoutedEventArgs e)
    {
        if (_stepGrabbing) return;

        _stepGrabbing = true;
        int remain = 3;
        StepGrabLabel.Text = $"{remain}s…";
        StepGrabButton.IsEnabled = false;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            remain--;
            if (remain > 0)
            {
                StepGrabLabel.Text = $"{remain}s…";
                return;
            }

            timer.Stop();
            var (x, y) = MouseSim.CursorPosition();
            StepXBox.Text = x.ToString();
            StepYBox.Text = y.ToString();
            StepPointBox.SelectedIndex = 0;
            StepGrabLabel.Text = "抓取";
            StepGrabButton.IsEnabled = true;
            _stepGrabbing = false;
            _context.Toast($"已抓取光标位置 {x}, {y}");
        };

        timer.Start();
        _context.Toast("3 秒后取光标位置，现在把鼠标移到目标点");
    }

    // ================================================================ 宏页

    private void RenderMacros()
    {
        MacroPanel.Children.Clear();
        MacroPanel.Children.Add(BuildRecorderCard());

        if (_macros.Count == 0)
        {
            MacroPanel.Children.Add(new TextBlock
            {
                Text = "还没有宏。点上面的「开始录制」，做一遍操作，再按 F10 结束。",
                FontSize = 11,
                Margin = new Thickness(2, 4, 2, 8),
                Foreground = Theme.Res("SubTextBrush"),
                TextWrapping = TextWrapping.Wrap
            });
        }

        foreach (var macro in _macros)
        {
            MacroPanel.Children.Add(BuildMacroRow(macro));
        }

        MacroPanel.Children.Add(BuildPlaySettings());
        UpdateFooter();
    }

    private FrameworkElement BuildRecorderCard()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var dot = new Border
        {
            Width = 9,
            Height = 9,
            CornerRadius = new CornerRadius(5),
            Margin = new Thickness(1, 4, 9, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Background = _recording ? Theme.Res("DangerBrush") : Theme.Res("InputBorderBrush")
        };
        Grid.SetColumn(dot, 0);
        grid.Children.Add(dot);

        var texts = new StackPanel();
        texts.Children.Add(new TextBlock
        {
            Text = _recording ? "正在录制…" : "录制宏",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Res("TextBrush")
        });
        texts.Children.Add(new TextBlock
        {
            Text = _recording
                ? $"已录 {InputHooks.Instance.RecordedCount} 条 · {(DateTime.Now - _recStart).TotalSeconds:0.0} s · 按 F10 结束"
                : "按 F9 或右边按钮开始，记录点击与按键（不录鼠标移动轨迹）",
            FontSize = 10.5,
            Margin = new Thickness(0, 3, 0, 0),
            TextWrapping = TextWrapping.Wrap,
            Foreground = Theme.Res("SubTextBrush")
        });
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        var action = new Button
        {
            Content = _recording ? "■ 停止" : "⏺ 开始录制",
            Height = 26,
            Padding = new Thickness(9, 0, 9, 0),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
            Style = (Style)FindResource(_recording ? "GhostButton" : "PrimaryButton")
        };
        action.Click += (_, _) => ToggleRecording();
        Grid.SetColumn(action, 2);
        grid.Children.Add(action);

        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Background = Theme.Res("CardBg"),
            BorderBrush = _recording ? Theme.Res("DangerBrush") : Theme.Res("SoftBorderBrush"),
            BorderThickness = new Thickness(1),
            Child = grid
        };
    }

    private FrameworkElement BuildMacroRow(ClickMacro macro)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(7),
            Background = Theme.Res("PrimaryWeakBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 9, 0),
            Child = new TextBlock
            {
                Text = "▶",
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Theme.Res("PrimaryBrush")
            }
        };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var texts = new StackPanel();
        texts.Children.Add(new TextBlock
        {
            Text = macro.Name,
            FontSize = 11.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Theme.Res("TextBrush")
        });
        texts.Children.Add(new TextBlock
        {
            Text = macro.Summary,
            FontSize = 10,
            Margin = new Thickness(0, 2, 0, 0),
            Foreground = Theme.Res("SubTextBrush")
        });
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);

        var ops = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var play = new Button
        {
            Content = "▶",
            Style = (Style)FindResource("GhostButton"),
            Height = 24,
            Width = 26,
            Padding = new Thickness(0),
            FontSize = 10,
            ToolTip = "回放"
        };
        play.Click += (_, _) => PlayMacro(macro);
        ops.Children.Add(play);

        var more = new Button
        {
            Content = "⋯",
            Style = (Style)FindResource("GhostButton"),
            Height = 24,
            Width = 26,
            Padding = new Thickness(0),
            Margin = new Thickness(4, 0, 0, 0),
            FontSize = 11
        };
        more.Click += (_, _) => ShowMacroMenu(macro, more);
        ops.Children.Add(more);

        Grid.SetColumn(ops, 2);
        grid.Children.Add(ops);

        return new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 7, 7, 7),
            Margin = new Thickness(0, 0, 0, 4),
            Background = Theme.Res("CardBg"),
            BorderBrush = Theme.Res("SoftBorderBrush"),
            BorderThickness = new Thickness(1),
            Child = grid
        };
    }

    private void ShowMacroMenu(ClickMacro macro, FrameworkElement anchor)
    {
        var menu = new ContextMenu { PlacementTarget = anchor, IsOpen = true };

        var rename = new MenuItem { Header = "重命名" };
        rename.Click += (_, _) =>
        {
            var name = _context.Prompt("重命名宏", macro.Name);
            if (string.IsNullOrWhiteSpace(name)) return;
            macro.Name = name.Trim();
            _context.Data.Save();
            RenderMacros();
        };
        menu.Items.Add(rename);

        var dup = new MenuItem { Header = "复制一份" };
        dup.Click += (_, _) =>
        {
            var copy = new ClickMacro
            {
                Name = macro.Name + " 副本",
                Events = macro.Events.Select(e => new MacroEvent
                {
                    T = e.T,
                    Kind = e.Kind,
                    X = e.X,
                    Y = e.Y,
                    Button = e.Button,
                    Vk = e.Vk,
                    Delta = e.Delta
                }).ToList(),
                DurationMs = macro.DurationMs
            };
            _context.Data.AddClickMacro(copy);
            _context.Data.Save();
            _macros = _context.Data.ClickMacrosList();
            RenderMacros();
            _context.Toast("已复制一份");
        };
        menu.Items.Add(dup);

        var export = new MenuItem { Header = "导出 .macro 文件…" };
        export.Click += (_, _) => ExportMacro(macro);
        menu.Items.Add(export);

        menu.Items.Add(new Separator());

        var remove = new MenuItem { Header = "删除" };
        remove.Click += (_, _) =>
        {
            if (!_context.Confirm("删除宏", $"确定删除「{macro.Name}」？", "删除")) return;
            _context.Data.RemoveClickMacro(macro);
            _context.Data.Save();
            _macros = _context.Data.ClickMacrosList();
            RenderMacros();
            _context.Toast("已删除");
        };
        menu.Items.Add(remove);
    }

    private void ExportMacro(ClickMacro macro)
    {
        var baseName = SafeFileName(macro.Name);
        if (baseName.EndsWith(".macro", StringComparison.OrdinalIgnoreCase))
        {
            baseName = baseName[..^".macro".Length];
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出宏",
            FileName = baseName + ".macro",
            DefaultExt = ".macro",
            AddExtension = true,
            Filter = "宏文件 (*.macro)|*.macro|JSON 文件 (*.json)|*.json|所有文件 (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            var json = System.Text.Json.JsonSerializer.Serialize(macro, new System.Text.Json.JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
            });

            System.IO.File.WriteAllText(dialog.FileName, json, System.Text.Encoding.UTF8);
            _context.Toast("已导出 " + System.IO.Path.GetFileName(dialog.FileName));
        }
        catch (Exception ex)
        {
            _context.Toast("导出失败：" + ex.Message);
        }
    }

    /// <summary>把宏名字里不能做文件名的字符换掉。</summary>
    private static string SafeFileName(string name)
    {
        var text = string.IsNullOrWhiteSpace(name) ? "macro" : name.Trim();
        foreach (var c in System.IO.Path.GetInvalidFileNameChars())
        {
            text = text.Replace(c, '_');
        }

        return text.Length > 60 ? text[..60] : text;
    }

    private FrameworkElement BuildPlaySettings()
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 12),
            Margin = new Thickness(0, 8, 0, 0),
            Background = Theme.Res("CardBg"),
            BorderBrush = Theme.Res("SoftBorderBrush"),
            BorderThickness = new Thickness(1)
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "回放设置",
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.Res("TextBrush"),
            Margin = new Thickness(0, 0, 0, 8)
        });

        // 速度
        var speedRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        speedRow.Children.Add(FieldLabel("速度", 34));
        var speeds = new[] { 0.5, 1.0, 1.5, 2.0 };
        foreach (var speed in speeds)
        {
            bool on = Math.Abs(_playSpeed - speed) < 0.01;
            var button = new Button
            {
                Content = speed.ToString("0.#") + "×",
                Height = 24,
                MinWidth = 34,
                Padding = new Thickness(6, 0, 6, 0),
                Margin = new Thickness(0, 0, 4, 0),
                FontSize = 10.5,
                Style = (Style)FindResource("GhostButton")
            };
            if (on)
            {
                button.Background = Theme.Res("PrimaryWeakBrush");
                button.Foreground = Theme.Res("PrimaryBrush");
                button.BorderBrush = Theme.Res("PrimaryBrush");
            }

            double picked = speed;
            button.Click += (_, _) =>
            {
                _playSpeed = picked;
                RenderMacros();
            };
            speedRow.Children.Add(button);
        }

        stack.Children.Add(speedRow);

        // 重复
        var repeatRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        repeatRow.Children.Add(FieldLabel("重复", 34));
        var repeatBox = NumBox(_playRepeat.ToString(), 52);
        repeatBox.LostFocus += (_, _) =>
        {
            int.TryParse(repeatBox.Text.Trim(), out int v);
            _playRepeat = Math.Clamp(v <= 0 ? 1 : v, 1, 9999);
            repeatBox.Text = _playRepeat.ToString();
        };
        repeatRow.Children.Add(repeatBox);
        repeatRow.Children.Add(FieldLabel("次", 18, 4));

        var infinite = new CheckBox
        {
            Content = "无限次",
            FontSize = 11,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Theme.Res("TextBrush"),
            IsChecked = _playInfinite
        };
        infinite.Checked += (_, _) =>
        {
            _playInfinite = true;
            repeatBox.IsEnabled = false;
        };
        infinite.Unchecked += (_, _) =>
        {
            _playInfinite = false;
            repeatBox.IsEnabled = true;
        };
        repeatBox.IsEnabled = !_playInfinite;
        repeatRow.Children.Add(infinite);
        stack.Children.Add(repeatRow);

        var hide = new CheckBox
        {
            Content = "回放时隐藏本窗口（避免挡住目标）",
            FontSize = 11,
            Foreground = Theme.Res("TextBrush"),
            IsChecked = _playHideWindow
        };
        hide.Checked += (_, _) => _playHideWindow = true;
        hide.Unchecked += (_, _) => _playHideWindow = false;
        stack.Children.Add(hide);

        card.Child = stack;
        return card;
    }

    // ---- 录制 ----

    private void Rec_Click(object sender, RoutedEventArgs e) => ToggleRecording();

    private void StopRec_Click(object sender, RoutedEventArgs e)
    {
        if (!_recording)
        {
            _context.Toast("当前没有在录制");
            return;
        }

        StopRecording();
    }

    private void OnRecordToggle() => Dispatcher.BeginInvoke(new Action(ToggleRecording));

    private void OnRecordStop() => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (_recording) StopRecording();
    }));

    private void OnRecordStepAdded(int count) => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (_recording && _tab == "macros") RenderMacros();
    }));

    private void ToggleRecording()
    {
        if (_recording) StopRecording();
        else StartRecording();
    }

    private void StartRecording()
    {
        if (MacroPlayer.Instance.IsRunning || ScriptRunner.Instance.IsRunning)
        {
            _context.Toast("先等脚本/回放跑完再录");
            return;
        }

        InputHooks.Instance.StartRecording();
        _recording = true;
        _recStart = DateTime.Now;

        _recTimer?.Stop();
        _recTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _recTimer.Tick += (_, _) =>
        {
            if (!_recording) return;
            if (_tab == "macros") RenderMacros();
            ShowStatus($"● 录制中 · 已录 {InputHooks.Instance.RecordedCount} 条 · {(DateTime.Now - _recStart).TotalSeconds:0.0} s", 0);
        };
        _recTimer.Start();

        RenderMacros();
        _context.Toast("开始录制，操作会被记录（不含鼠标移动）");
    }

    private void StopRecording()
    {
        _recTimer?.Stop();
        _recTimer = null;
        _recording = false;

        var events = InputHooks.Instance.StopRecording(out int durationMs);
        HideStatus();

        if (events.Count == 0)
        {
            _context.Toast("这一次没录到任何操作");
            RenderMacros();
            return;
        }

        var macro = new ClickMacro
        {
            Name = "录制 " + DateTime.Now.ToString("HHmmss"),
            Events = events,
            DurationMs = durationMs
        };

        _context.Data.AddClickMacro(macro);
        _context.Data.Save();
        _macros = _context.Data.ClickMacrosList();

        RenderMacros();
        _context.Toast($"已保存「{macro.Name}」· {events.Count} 条事件");
    }

    // ---- 回放 ----

    private void PlayMacro(ClickMacro macro)
    {
        if (MacroPlayer.Instance.IsRunning)
        {
            _context.Toast("正在回放，先点停止");
            return;
        }

        if (macro.Events.Count == 0)
        {
            _context.Toast("这个宏是空的");
            return;
        }

        int repeat = _playInfinite ? 9999 : Math.Max(1, _playRepeat);

        if (_playHideWindow)
        {
            var window = Window.GetWindow(this);
            window?.Hide();
        }

        if (!MacroPlayer.Instance.Start(macro, _playSpeed, repeat))
        {
            _context.Toast("启动回放失败");
            return;
        }

        _context.Toast($"回放「{macro.Name}」");
    }

    private void OnMacroProgress(int done, int total, int round)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            double fraction = total == 0 ? 0 : (double)done / total;
            ShowStatus($"宏回放中 · 第 {Math.Min(done + 1, total)}/{total} 个事件 · 第 {round} 轮", fraction);
        }));
    }

    private void OnMacroFinished(string reason)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            HideStatus();

            var window = Window.GetWindow(this);
            if (window is { IsVisible: false })
            {
                window.Show();
                window.Activate();
            }

            _context.Toast("宏" + reason);
            if (_tab == "macros") RenderMacros();
        }));
    }

    // ================================================================ 状态条

    private void ShowStatus(string text, double fraction)
    {
        StatusBar.Visibility = Visibility.Visible;
        StatusText.Text = text;

        double width = StatusTrack.ActualWidth > 0 ? StatusTrack.ActualWidth : 260;
        StatusFill.Width = Math.Max(0, Math.Min(1, fraction)) * width;
    }

    private void HideStatus()
    {
        StatusBar.Visibility = Visibility.Collapsed;
        StatusFill.Width = 0;
    }
}
