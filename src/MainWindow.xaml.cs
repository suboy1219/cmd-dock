using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CmdDock.Controls;
using CmdDock.Interop;
using CmdDock.Models;
using CmdDock.Services;
using CmdDock.Terminal;

namespace CmdDock;

public partial class MainWindow : Window
{
    private sealed class TerminalTab
    {
        public PaneNode Root { get; set; } = null!;
        public TerminalPane Active { get; set; } = null!;
        public FrameworkElement Element { get; set; } = null!;
        public string Title { get; set; } = string.Empty;
    }

    private readonly SettingsService _settingsService;
    private readonly AppSettings _settings;
    private readonly TrayIconService _trayIcon;
    private readonly string? _startupDirectory;
    private readonly UpdateService _updateService = new();
    private readonly CancellationTokenSource _updateCancellation = new();
    private bool _checkingForUpdates;
    private UpdateCheckResult? _availableUpdate;
    private readonly List<TerminalTab> _tabs = new();
    private readonly DispatcherTimer _toastTimer;
    private TerminalTab? _activeTab;
    private ThemePalette _theme;
    private bool _fullScreen;
    private bool _isExiting;
    private WindowState _restoreState = WindowState.Normal;
    private string _defaultStatus = string.Empty;

    public MainWindow(SettingsService settingsService, AppSettings settings, string? startupDirectory = null)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _settings = settings;
        _startupDirectory = startupDirectory;
        _theme = ThemePalette.FromKey(settings.Theme);
        _trayIcon = new TrayIconService();
        _trayIcon.ShowRequested += RestoreFromTray;
        _trayIcon.MinimizeRequested += () => WindowState = WindowState.Minimized;
        _trayIcon.ExitRequested += ExitFromTray;

        _toastTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(4),
        };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            StatusInfo.Text = _defaultStatus;
        };

        RestoreWindowPlacement();
        _restoreState = WindowState;
        ApplyTheme();
        Opacity = _settings.WindowOpacity;
        FontSizeText.Text = _settings.FontSize.ToString("0.#");
        StateChanged += (_, _) =>
        {
            if (WindowState != WindowState.Minimized)
            {
                _restoreState = WindowState;
            }

            UpdateMaximizeGlyph();
            if (WindowState == WindowState.Minimized && !_isExiting)
            {
                MinimizeToTray();
            }
        };
        Closing += OnClosing;
        Loaded += async (_, _) =>
        {
            CreateTab(GetStartupProfile());
            UpdateMaximizeGlyph();
            _trayIcon.ShowIcon();
            if (_settings.CheckForUpdatesOnStartup)
            {
                await CheckForUpdatesAsync(manual: false);
            }
        };
    }

    private void RestoreWindowPlacement()
    {
        if (_settings.RestoreWindow)
        {
            Width = Math.Max(MinWidth, _settings.WindowWidth);
            Height = Math.Max(MinHeight, _settings.WindowHeight);
            if (!double.IsNaN(_settings.WindowLeft) && !double.IsNaN(_settings.WindowTop))
            {
                Left = _settings.WindowLeft;
                Top = _settings.WindowTop;
            }
            else
            {
                WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (_settings.WindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private ShellProfile GetDefaultProfile()
    {
        var profile = _settings.Profiles.FirstOrDefault(p => p.Id == _settings.DefaultProfile)
                      ?? _settings.Profiles.First();
        return profile;
    }

    private ShellProfile GetStartupProfile()
    {
        var profile = GetDefaultProfile();
        if (string.IsNullOrWhiteSpace(_startupDirectory))
        {
            return profile;
        }

        var startupProfile = profile.Clone();
        startupProfile.WorkingDirectory = _startupDirectory;
        return startupProfile;
    }

    private TerminalTab CreateTab(ShellProfile profile)
    {
        var pane = CreatePane(profile);
        var tab = new TerminalTab
        {
            Root = pane,
            Active = pane,
            Element = pane.Container,
            Title = profile.Name,
        };
        _tabs.Add(tab);
        ActivateTab(tab);
        RefreshTabStrip();
        pane.View.Focus();
        return tab;
    }

    private TerminalPane CreatePane(ShellProfile profile)
    {
        var session = new TerminalSession(profile, 100, 28, _settings.ScrollbackLines);
        var view = new TerminalView(
            session,
            _theme,
            _settings.FontFamily,
            _settings.FontSize,
            _settings.CursorBlink)
        {
            CopyOnSelect = _settings.CopyOnSelect,
        };

        var container = new Border
        {
            Child = view,
            BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent,
            Background = Brushes.Transparent,
            SnapsToDevicePixels = true,
        };

        var pane = new TerminalPane(session, view, container);

        view.FontZoomRequested += delta => AdjustFontSize(delta);
        view.RestartRequested += () => RestartTerminal(view);
        view.ContextMenuRequested += ShowTerminalContextMenu;
        view.GotKeyboardFocus += (_, _) => SetActivePane(pane);
        session.Updated += () => UpdateStatus();
        session.Exited += code =>
        {
            UpdateStatus();
            RefreshTabStrip();
        };
        session.TitleChanged += _ => RefreshTabStrip();
        session.Bell += () => SystemSoundsBeep();

        session.Start();
        return pane;
    }

    private void RestartTerminal(TerminalView view)
    {
        if (view.Session.Restart())
        {
            view.Focus();
            ShowToast("终端已重新启动");
        }

        UpdateStatus();
        RefreshTabStrip();
    }

    private void ShowTerminalContextMenu(TerminalView view)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = view,
            Placement = PlacementMode.MousePoint,
        };

        var copyItem = CreateMenuItem("复制", () =>
        {
            view.CopySelection();
            view.ClearSelection();
            view.Focus();
        });
        copyItem.IsEnabled = view.HasSelection;
        menu.Items.Add(copyItem);

        menu.Items.Add(CreateMenuItem("粘贴", () =>
        {
            view.Paste();
            view.Focus();
        }));
        menu.Items.Add(CreateMenuItem("全选", () =>
        {
            view.SelectAll();
            view.Focus();
        }));
        menu.Items.Add(new Separator());

        var commands = new MenuItem { Header = "常用命令" };
        var commonCommands = _settings.CommonCommands ?? new List<CommonCommand>();
        if (commonCommands.Count == 0)
        {
            commands.Items.Add(new MenuItem { Header = "暂无常用命令", IsEnabled = false });
        }
        else
        {
            foreach (var command in commonCommands)
            {
                var commandText = command.Command;
                var runImmediately = command.RunImmediately;
                commands.Items.Add(CreateMenuItem(EscapeMenuHeader(command.MenuHeader), () =>
                {
                    if (runImmediately)
                    {
                        view.RunCommand(commandText);
                        view.Focus();
                    }
                    else
                    {
                        InsertCommonCommand(view, commandText);
                    }
                }));
            }
        }

        commands.Items.Add(new Separator());
        commands.Items.Add(CreateMenuItem("编辑常用命令…", () => OpenSettings(focusCommonCommands: true)));
        menu.Items.Add(commands);

        menu.Items.Add(new Separator());
        menu.Items.Add(CreateMenuItem("新建标签页  (Ctrl+T)", () => CreateTab(GetDefaultProfile())));
        menu.Items.Add(CreateMenuItem("左右分屏  (Ctrl+Shift+D)", () => SplitActive(Orientation.Vertical)));
        menu.Items.Add(CreateMenuItem("上下分屏  (Ctrl+Shift+E)", () => SplitActive(Orientation.Horizontal)));
        if (_activeTab != null && _activeTab.Root.Leaves().Count() > 1)
        {
            menu.Items.Add(CreateMenuItem("关闭当前分屏  (Ctrl+W)", CloseActivePane));
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(CreateMenuItem("查找  (Ctrl+F)", ToggleSearch));
        menu.Items.Add(CreateMenuItem("命令历史  (Ctrl+H)", ToggleHistory));
        menu.Items.Add(CreateMenuItem("书签  (Ctrl+Shift+B)", ToggleBookmarks));
        menu.Items.Add(CreateMenuItem("设置  (Ctrl+,)", OpenSettings));
        menu.Items.Add(new Separator());
        menu.Items.Add(CreateMenuItem("重启终端", () => RestartTerminal(view)));

        menu.Closed += (_, _) => view.Focus();
        menu.IsOpen = true;
    }

    private static MenuItem CreateMenuItem(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    private static string EscapeMenuHeader(string text) => text.Replace("_", "__");

    private static void InsertCommonCommand(TerminalView view, string command)
    {
        view.InsertCommandText(command);
        view.Focus();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool MessageBeep(uint uType);

    private static void SystemSoundsBeep()
    {
        try
        {
            MessageBeep(0xFFFFFFFF);
        }
        catch (Exception)
        {
        }
    }

    private void ActivateTab(TerminalTab tab)
    {
        if (!_tabs.Contains(tab))
        {
            return;
        }

        _activeTab = tab;
        PaneHost.Children.Clear();
        PaneHost.Children.Add(tab.Element);
        SetActivePane(tab.Active);
        RefreshTabStrip();
        UpdateStatus();
        tab.Active.View.Focus();
    }

    private void SetActivePane(TerminalPane pane)
    {
        if (_activeTab == null)
        {
            return;
        }

        if (!_activeTab.Root.Leaves().Contains(pane))
        {
            return;
        }

        _activeTab.Active = pane;
        foreach (var leaf in _activeTab.Root.Leaves())
        {
            leaf.Container.BorderBrush = ReferenceEquals(leaf, pane)
                ? new SolidColorBrush(_theme.Accent) { Opacity = 0.75 }
                : Brushes.Transparent;
        }

        UpdateStatus();
    }

    private void SplitActive(Orientation orientation)
    {
        var tab = _activeTab;
        if (tab == null)
        {
            return;
        }

        var leaf = tab.Active;
        var newPane = CreatePane(leaf.Session.Profile);
        var split = new SplitPane(orientation)
        {
            First = leaf,
            Second = newPane,
        };
        leaf.Parent = split;
        newPane.Parent = split;

        if (tab.Root == leaf)
        {
            tab.Root = split;
        }
        else
        {
            var oldParent = FindParentOf(tab.Root, leaf);
            if (oldParent != null)
            {
                split.Parent = oldParent;
                if (ReferenceEquals(oldParent.First, leaf))
                {
                    oldParent.First = split;
                }
                else
                {
                    oldParent.Second = split;
                }
            }
        }

        RebuildTab(tab, newPane);
    }

    private static SplitPane? FindParentOf(PaneNode root, PaneNode child)
    {
        if (root is SplitPane split)
        {
            if (ReferenceEquals(split.First, child) || ReferenceEquals(split.Second, child))
            {
                return split;
            }

            return FindParentOf(split.First, child) ?? FindParentOf(split.Second, child);
        }

        return null;
    }

    private void RebuildTab(TerminalTab tab, TerminalPane? focusPane = null)
    {
        foreach (var leaf in tab.Root.Leaves())
        {
            Detach(leaf.Container);
        }

        PaneHost.Children.Clear();
        var element = BuildElement(tab.Root);
        tab.Element = element;
        PaneHost.Children.Add(element);
        tab.Active = focusPane ?? tab.Root.Leaves().First();
        SetActivePane(tab.Active);
        RefreshTabStrip();
        tab.Active.View.Focus();
    }

    private FrameworkElement BuildElement(PaneNode node)
    {
        if (node is TerminalPane leaf)
        {
            return leaf.Container;
        }

        var split = (SplitPane)node;
        var grid = new Grid { Background = Brushes.Transparent };
        split.Host = grid;

        if (split.Orientation == Orientation.Vertical)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var first = BuildElement(split.First);
            var second = BuildElement(split.Second);
            Grid.SetColumn(first, 0);
            Grid.SetColumn(second, 2);
            grid.Children.Add(first);
            grid.Children.Add(second);

            var splitter = CreateSplitter();
            splitter.Width = 5;
            splitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            splitter.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetColumn(splitter, 1);
            grid.Children.Add(splitter);
        }
        else
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(5) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var first = BuildElement(split.First);
            var second = BuildElement(split.Second);
            Grid.SetRow(first, 0);
            Grid.SetRow(second, 2);
            grid.Children.Add(first);
            grid.Children.Add(second);

            var splitter = CreateSplitter();
            splitter.Height = 5;
            splitter.HorizontalAlignment = HorizontalAlignment.Stretch;
            splitter.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetRow(splitter, 1);
            grid.Children.Add(splitter);
        }

        return grid;
    }

    private GridSplitter CreateSplitter()
    {
        return new GridSplitter
        {
            Background = new SolidColorBrush(_theme.Border),
            ShowsPreview = false,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            ResizeDirection = GridResizeDirection.Auto,
            Focusable = false,
        };
    }

    private static void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel:
                panel.Children.Remove(element);
                break;
            case ContentControl contentControl:
                contentControl.Content = null;
                break;
            case Decorator decorator:
                decorator.Child = null;
                break;
        }
    }

    private void CloseActivePane()
    {
        var tab = _activeTab;
        if (tab == null)
        {
            return;
        }

        var leaf = tab.Active;
        if (tab.Root is TerminalPane)
        {
            CloseTab(tab);
            return;
        }

        var parent = leaf.Parent;
        if (parent == null)
        {
            CloseTab(tab);
            return;
        }

        var sibling = ReferenceEquals(parent.First, leaf) ? parent.Second : parent.First;
        var grand = parent.Parent;
        sibling.Parent = grand;
        if (grand == null)
        {
            tab.Root = sibling;
        }
        else if (ReferenceEquals(grand.First, parent))
        {
            grand.First = sibling;
        }
        else
        {
            grand.Second = sibling;
        }

        DisposePane(leaf);
        var focusLeaf = sibling.Leaves().FirstOrDefault();
        RebuildTab(tab, focusLeaf);
    }

    private void CloseTab(TerminalTab tab)
    {
        if (!_tabs.Contains(tab))
        {
            return;
        }

        var index = _tabs.IndexOf(tab);
        _tabs.Remove(tab);
        foreach (var leaf in tab.Root.Leaves().ToList())
        {
            DisposePane(leaf);
        }

        if (_tabs.Count == 0)
        {
            Close();
            return;
        }

        if (ReferenceEquals(_activeTab, tab))
        {
            ActivateTab(_tabs[Math.Clamp(index - 1, 0, _tabs.Count - 1)]);
        }
        else
        {
            RefreshTabStrip();
        }
    }

    private void DisposePane(TerminalPane pane)
    {
        if (_settings.SaveTranscripts)
        {
            try
            {
                var text = pane.Session.Buffer.GetAllText();
                if (text.Length > 20)
                {
                    _settingsService.SaveTranscript(pane.Session.Profile.Name, text);
                }
            }
            catch (Exception)
            {
            }
        }

        pane.Session.Dispose();
    }

    private void RefreshTabStrip()
    {
        TabStrip.Children.Clear();
        foreach (var tab in _tabs)
        {
            TabStrip.Children.Add(CreateTabHeader(tab));
        }

        foreach (var leaf in _tabs.SelectMany(t => t.Root.Leaves()))
        {
            var active = _activeTab != null && ReferenceEquals(leaf, _activeTab.Active);
            leaf.Container.BorderBrush = active
                ? new SolidColorBrush(_theme.Accent) { Opacity = 0.75 }
                : Brushes.Transparent;
        }
    }

    private FrameworkElement CreateTabHeader(TerminalTab tab)
    {
        var active = ReferenceEquals(tab, _activeTab);
        var border = new Border
        {
            Height = 30,
            MinWidth = 96,
            MaxWidth = 240,
            Margin = new Thickness(0, 0, 3, 0),
            Padding = new Thickness(9, 0, 4, 0),
            CornerRadius = new CornerRadius(6),
            Background = active
                ? new SolidColorBrush(_theme.PanelHover)
                : Brushes.Transparent,
            BorderBrush = active ? new SolidColorBrush(_theme.Border) : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = new TextBlock
        {
            Text = tab.Active.Session.Profile.Badge,
            FontSize = 9,
            FontFamily = new FontFamily("Consolas"),
            Foreground = new SolidColorBrush(_theme.Accent),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 6, 0),
        };
        Grid.SetColumn(badge, 0);
        grid.Children.Add(badge);

        var title = new TextBlock
        {
            Text = BuildTabTitle(tab),
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(active ? _theme.Foreground : _theme.Muted),
        };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);

        var close = new Button
        {
            Content = "✕",
            Width = 18,
            Height = 18,
            FontSize = 9,
            Margin = new Thickness(6, 0, 0, 0),
            Style = (Style)FindResource("IconButton"),
            ToolTip = "关闭标签页",
        };
        close.Click += (_, e) =>
        {
            e.Handled = true;
            CloseTab(tab);
        };
        Grid.SetColumn(close, 2);
        grid.Children.Add(close);

        border.Child = grid;
        border.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left)
            {
                ActivateTab(tab);
                e.Handled = true;
            }
        };
        border.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                CloseTab(tab);
                e.Handled = true;
            }
        };
        border.ToolTip = tab.Active.Session.Profile.CommandLine;
        return border;
    }

    private static string BuildTabTitle(TerminalTab tab)
    {
        var paneCount = tab.Root.Leaves().Count();
        var shell = tab.Active.Session.Profile.Name;
        var title = tab.Active.Session.LastTitle.Trim();

        if (string.IsNullOrWhiteSpace(title)
            || title.Equals("Command Prompt", StringComparison.OrdinalIgnoreCase)
            || title.Equals("Windows PowerShell", StringComparison.OrdinalIgnoreCase)
            || title.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || title.Contains('\\')
            || title.Contains('/'))
        {
            title = shell;
        }

        if (title.Length > 34)
        {
            title = "…" + title[^33..];
        }

        return paneCount > 1 ? $"{title} ({paneCount})" : title;
    }

    private void UpdateStatus()
    {
        var tab = _activeTab;
        if (tab == null)
        {
            StatusInfo.Text = string.Empty;
            return;
        }

        var session = tab.Active.Session;
        var paneCount = tab.Root.Leaves().Count();
        var state = session.HasExited ? $"已退出 ({session.ExitCode})" : $"PID {session.ProcessId}";
        var zoom = $"字体 {_settings.FontSize:0.#}";
        _defaultStatus = $"{session.Profile.Name} · {session.Buffer.Columns}×{session.Buffer.Rows} · {state} · {paneCount} 窗格 · {zoom}";
        if (!_toastTimer.IsEnabled)
        {
            StatusInfo.Text = _defaultStatus;
        }
    }

    private void ShowToast(string message)
    {
        _toastTimer.Stop();
        StatusInfo.Text = message;
        _toastTimer.Start();
    }

    private void AdjustFontSize(double delta)
    {
        SetFontSize(_settings.FontSize + delta);
    }

    private void SetFontSize(double size)
    {
        _settings.FontSize = Math.Clamp(size, 9, 36);
        FontSizeText.Text = _settings.FontSize.ToString("0.#");
        foreach (var view in _tabs.SelectMany(t => t.Root.Leaves()).Select(l => l.View))
        {
            view.FontSize = _settings.FontSize;
        }

        _settingsService.Save(_settings);
        UpdateStatus();
    }

    private void ApplyTheme()
    {
        _theme = ThemePalette.FromKey(_settings.Theme);
        var resources = Application.Current.Resources;
        SetBrush(resources, "WindowBrush", _theme.Background);
        SetBrush(resources, "PanelBrush", _theme.Panel);
        SetBrush(resources, "PanelHoverBrush", _theme.PanelHover);
        SetBrush(resources, "BorderBrush", _theme.Border);
        SetBrush(resources, "AccentBrush", _theme.Accent);
        SetBrush(resources, "TextBrush", _theme.Foreground);
        SetBrush(resources, "MutedBrush", _theme.Muted);
        SetBrush(resources, "AccentSoftBrush", Color.FromArgb(0x38, _theme.Accent.R, _theme.Accent.G, _theme.Accent.B));
        SetBrush(resources, "ScrollThumbBrush", Color.FromArgb(0x66, _theme.Foreground.R, _theme.Foreground.G, _theme.Foreground.B));
        Background = new SolidColorBrush(_theme.Background);

        foreach (var view in _tabs.SelectMany(t => t.Root.Leaves()).Select(l => l.View))
        {
            view.ApplyTheme(_theme);
        }

        foreach (var splitter in FindSplitters(PaneHost))
        {
            splitter.Background = new SolidColorBrush(_theme.Border);
        }

        UpdateThemeButton();
        RefreshTabStrip();
    }

    private void UpdateThemeButton()
    {
        ThemeButton.Content = _theme.IsLight ? "☾" : "☀";
        ThemeButton.ToolTip = _theme.IsLight ? "切换到暗色" : "切换到亮色";
    }

    private static void SetBrush(ResourceDictionary resources, string key, Color color)
    {
        if (resources[key] is SolidColorBrush brush && !brush.IsFrozen)
        {
            brush.Color = color;
        }
        else
        {
            resources[key] = new SolidColorBrush(color);
        }
    }

    private static IEnumerable<GridSplitter> FindSplitters(DependencyObject parent)
    {
        var count = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is GridSplitter splitter)
            {
                yield return splitter;
            }

            foreach (var nested in FindSplitters(child))
            {
                yield return nested;
            }
        }
    }

    private void ToggleSearch()
    {
        if (SearchPanel.Visibility == Visibility.Visible)
        {
            CloseSearch();
            return;
        }

        HistoryPanel.Visibility = Visibility.Collapsed;
        BookmarkPanel.Visibility = Visibility.Collapsed;
        SearchPanel.Visibility = Visibility.Visible;
        var selected = _activeTab?.Active.View.SelectedText;
        if (!string.IsNullOrWhiteSpace(selected) && !selected.Contains('\n'))
        {
            SearchBox.Text = selected.Trim();
        }

        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private void CloseSearch()
    {
        SearchBox.Clear();
        SearchPanel.Visibility = Visibility.Collapsed;
        _activeTab?.Active.View.SetSearch(string.Empty);
        _activeTab?.Active.View.Focus();
    }

    private void ToggleHistory()
    {
        if (HistoryPanel.Visibility == Visibility.Visible)
        {
            HistoryPanel.Visibility = Visibility.Collapsed;
            _activeTab?.Active.View.Focus();
            return;
        }

        CloseSearch();
        BookmarkPanel.Visibility = Visibility.Collapsed;
        RefreshHistory();
        HistoryPanel.Visibility = Visibility.Visible;
        HistoryList.Focus();
        if (HistoryList.Items.Count > 0)
        {
            HistoryList.SelectedIndex = 0;
        }
    }

    private void RefreshHistory()
    {
        HistoryList.Items.Clear();
        var session = _activeTab?.Active.Session;
        if (session == null)
        {
            return;
        }

        foreach (var command in session.History.AsEnumerable().Reverse().Take(200))
        {
            HistoryList.Items.Add(new ListBoxItem
            {
                Content = command,
                ToolTip = command,
            });
        }

        if (HistoryList.Items.Count == 0)
        {
            HistoryList.Items.Add(new ListBoxItem
            {
                Content = "（暂无历史，执行几条命令后再打开）",
                Foreground = new SolidColorBrush(_theme.Muted),
                IsEnabled = false,
            });
        }
    }

    private void ToggleBookmarks()
    {
        if (BookmarkPanel.Visibility == Visibility.Visible)
        {
            BookmarkPanel.Visibility = Visibility.Collapsed;
            _activeTab?.Active.View.Focus();
            return;
        }

        CloseSearch();
        HistoryPanel.Visibility = Visibility.Collapsed;
        RefreshBookmarks();
        BookmarkPanel.Visibility = Visibility.Visible;
        BookmarkPathBox.Focus();
    }

    private void RefreshBookmarks()
    {
        BookmarkList.Items.Clear();
        foreach (var bookmark in _settings.Bookmarks)
        {
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = bookmark.Name,
                FontSize = 12.5,
                Foreground = new SolidColorBrush(_theme.Foreground),
            });
            stack.Children.Add(new TextBlock
            {
                Text = bookmark.ExpandedPath,
                FontSize = 11,
                Foreground = new SolidColorBrush(_theme.Muted),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            BookmarkList.Items.Add(new ListBoxItem
            {
                Content = stack,
                Tag = bookmark,
            });
        }
    }

    private void OpenSettings() => OpenSettings(focusCommonCommands: false);

    private void OpenSettings(bool focusCommonCommands)
    {
        var window = new SettingsWindow(_settings, _theme, focusCommonCommands) { Owner = this };
        if (window.ShowDialog() == true)
        {
            ApplyTheme();
            Opacity = _settings.WindowOpacity;
            FontSizeText.Text = _settings.FontSize.ToString("0.#");
            foreach (var view in _tabs.SelectMany(t => t.Root.Leaves()).Select(l => l.View))
            {
                view.ApplyFont(_settings.FontFamily, _settings.FontSize);
                view.CursorBlinkEnabled = _settings.CursorBlink;
                view.CopyOnSelect = _settings.CopyOnSelect;
            }

            foreach (var session in _tabs.SelectMany(t => t.Root.Leaves()).Select(l => l.Session))
            {
                session.Buffer.ScrollbackLimit = _settings.ScrollbackLines;
            }

            _settingsService.Save(_settings);
            RefreshTabStrip();
            UpdateStatus();
        }
    }

    private void SaveActiveTranscript()
    {
        var session = _activeTab?.Active.Session;
        if (session == null)
        {
            return;
        }

        var path = _settingsService.SaveTranscript(session.Profile.Name, session.Buffer.GetAllText());
        ShowToast(path == null ? "保存输出失败" : $"输出已保存：{path}");
    }

    private void CycleTab(int direction)
    {
        if (_tabs.Count == 0 || _activeTab == null)
        {
            return;
        }

        var index = _tabs.IndexOf(_activeTab);
        index = (index + direction + _tabs.Count) % _tabs.Count;
        ActivateTab(_tabs[index]);
    }

    private void ToggleFullScreen()
    {
        _fullScreen = !_fullScreen;
        if (_fullScreen)
        {
            TitleRow.Height = new GridLength(0);
            StatusRow.Height = new GridLength(0);
            TitleBar.Visibility = Visibility.Collapsed;
            StatusBar.Visibility = Visibility.Collapsed;
            WindowState = WindowState.Maximized;
        }
        else
        {
            TitleRow.Height = new GridLength(40);
            StatusRow.Height = new GridLength(26);
            TitleBar.Visibility = Visibility.Visible;
            StatusBar.Visibility = Visibility.Visible;
        }
    }

    private void UpdateMaximizeGlyph()
    {
        if (MaximizeButton != null)
        {
            MaximizeButton.Content = WindowState == WindowState.Maximized ? "❐" : "□";
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

        if (key == Key.Escape)
        {
            if (SearchPanel.Visibility == Visibility.Visible)
            {
                CloseSearch();
                e.Handled = true;
                return;
            }

            if (HistoryPanel.Visibility == Visibility.Visible)
            {
                HistoryPanel.Visibility = Visibility.Collapsed;
                _activeTab?.Active.View.Focus();
                e.Handled = true;
                return;
            }

            if (BookmarkPanel.Visibility == Visibility.Visible)
            {
                BookmarkPanel.Visibility = Visibility.Collapsed;
                _activeTab?.Active.View.Focus();
                e.Handled = true;
                return;
            }
        }

        if (key == Key.F11)
        {
            ToggleFullScreen();
            e.Handled = true;
            return;
        }

        if (!ctrl || alt)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        if (key is >= Key.D1 and <= Key.D9 && !shift)
        {
            var index = key - Key.D1;
            if (index < _tabs.Count)
            {
                ActivateTab(_tabs[index]);
            }

            e.Handled = true;
            return;
        }

        switch (key)
        {
            case Key.T:
                if (shift)
                {
                    var profile = _settings.Profiles.FirstOrDefault(p => p.Id == "powershell") ?? GetDefaultProfile();
                    CreateTab(profile);
                }
                else
                {
                    CreateTab(GetDefaultProfile());
                }

                e.Handled = true;
                return;
            case Key.W:
                if (shift)
                {
                    if (_activeTab != null)
                    {
                        CloseTab(_activeTab);
                    }
                }
                else
                {
                    CloseActivePane();
                }

                e.Handled = true;
                return;
            case Key.Tab:
                CycleTab(shift ? -1 : 1);
                e.Handled = true;
                return;
            case Key.F:
                ToggleSearch();
                e.Handled = true;
                return;
            case Key.H:
                ToggleHistory();
                e.Handled = true;
                return;
            case Key.B when shift:
                ToggleBookmarks();
                e.Handled = true;
                return;
            case Key.D when shift:
                SplitActive(Orientation.Vertical);
                e.Handled = true;
                return;
            case Key.E when shift:
                SplitActive(Orientation.Horizontal);
                e.Handled = true;
                return;
            case Key.S when shift:
                SaveActiveTranscript();
                e.Handled = true;
                return;
            case Key.OemComma:
                OpenSettings();
                e.Handled = true;
                return;
            case Key.OemPlus:
            case Key.Add:
                AdjustFontSize(1);
                e.Handled = true;
                return;
            case Key.OemMinus:
            case Key.Subtract:
                AdjustFontSize(-1);
                e.Handled = true;
                return;
            case Key.D0:
            case Key.NumPad0:
                SetFontSize(15);
                e.Handled = true;
                return;
            case Key.PageUp when shift && _activeTab != null:
                _activeTab.Active.View.ScrollPage(-1);
                e.Handled = true;
                return;
            case Key.PageDown when shift && _activeTab != null:
                _activeTab.Active.View.ScrollPage(1);
                e.Handled = true;
                return;
        }

        base.OnPreviewKeyDown(e);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
        {
            return;
        }

        var source = e.OriginalSource as DependencyObject;
        if (FindAncestor<Button>(source) != null
            || FindAncestor<ScrollBar>(source) != null
            || (!ReferenceEquals(source, TabStrip) && HasAncestor(source, TabStrip)))
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }

        WindowDrag.Begin(this);
        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current != null)
        {
            if (current is T match)
            {
                return match;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return null;
    }

    private static bool HasAncestor(DependencyObject? current, DependencyObject target)
    {
        while (current != null)
        {
            if (ReferenceEquals(current, target))
            {
                return true;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void NewTabButton_Click(object sender, RoutedEventArgs e) => CreateTab(GetDefaultProfile());

    private void ProfileMenuButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = ProfileMenuButton,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        foreach (var profile in _settings.Profiles)
        {
            var item = new MenuItem
            {
                Header = $"{profile.Badge}  {profile.Name}",
            };
            item.Click += (_, _) => CreateTab(profile);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void HelpButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = HelpButton,
            Placement = PlacementMode.Bottom,
        };
        menu.Items.Add(CreateMenuItem("使用说明", () => OpenWebPage(UpdateService.ProjectUrl + "#readme")));
        menu.Items.Add(CreateMenuItem("GitHub 项目主页", () => OpenWebPage(UpdateService.ProjectUrl)));
        menu.Items.Add(CreateMenuItem("反馈问题", () => OpenWebPage(UpdateService.ProjectUrl + "/issues")));
        menu.Items.Add(new Separator());
        var checkItem = new MenuItem
        {
            Header = _checkingForUpdates ? "正在检测更新…" : "检测更新",
            IsEnabled = !_checkingForUpdates,
        };
        checkItem.Click += async (_, _) => await CheckForUpdatesAsync(manual: true);
        menu.Items.Add(checkItem);
        menu.Items.Add(CreateMenuItem("关于 CmdDock", () => MessageBox.Show(this,
            $"CmdDock {UpdateService.CurrentVersion.ToString(3)}\n\n多标签、分屏的 Windows 终端。\n\n{UpdateService.ProjectUrl}",
            "关于 CmdDock", MessageBoxButton.OK, MessageBoxImage.Information)));
        menu.IsOpen = true;
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (_checkingForUpdates || _isExiting)
        {
            return;
        }

        _checkingForUpdates = true;
        if (manual)
        {
            ShowToast("正在检查更新…");
        }

        try
        {
            var result = await _updateService.CheckAsync(_updateCancellation.Token);
            if (_isExiting)
            {
                return;
            }

            if (result?.IsUpdateAvailable == true)
            {
                _availableUpdate = result;
                UpdateText.Text = $"发现新版本 {result.TagName}（当前 {result.CurrentVersion.ToString(3)}）";
                UpdateBanner.Visibility = Visibility.Visible;
                if (manual)
                {
                    ShowToast($"发现新版本 {result.TagName}，点击“前往下载”查看发布说明和下载文件。");
                }
            }
            else if (manual)
            {
                MessageBox.Show(this,
                    result == null ? "暂时没有可用的正式发布版。" : $"当前已是最新版本（{result.CurrentVersion.ToString(3)}）。",
                    "检查更新", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex) when (ex is System.Net.Http.HttpRequestException
                                   or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (manual && !_isExiting)
            {
                MessageBox.Show(this, "无法检查更新，请检查网络连接后重试。GitHub 暂时不可用或请求次数受限时也可能出现此提示。",
                    "检查更新", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            _checkingForUpdates = false;
        }
    }

    private void DownloadUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate != null)
        {
            OpenWebPage(_availableUpdate.ReleaseUrl);
        }
    }

    private void DismissUpdate_Click(object sender, RoutedEventArgs e) => UpdateBanner.Visibility = Visibility.Collapsed;

    private void OpenWebPage(string url)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show(this, $"无法打开浏览器，请手动访问：\n{url}", "CmdDock",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ThemeButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.Theme = _theme.IsLight ? "dark" : "light";
        ApplyTheme();
        _settingsService.Save(_settings);
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MinimizeToTray()
    {
        if (_isExiting)
        {
            return;
        }

        _trayIcon.ShowIcon();
        ShowInTaskbar = false;
        WindowTaskbar.SetToolWindow(this, true);
        Hide();
    }

    private void RestoreFromTray()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RestoreFromTray);
            return;
        }

        if (_isExiting)
        {
            return;
        }

        WindowTaskbar.SetToolWindow(this, false);
        ShowInTaskbar = true;
        if (WindowState == WindowState.Minimized)
        {
            WindowState = _restoreState;
        }

        Show();
        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    private void ExitFromTray()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(ExitFromTray);
            return;
        }

        Close();
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void SplitVertical_Click(object sender, RoutedEventArgs e) => SplitActive(Orientation.Vertical);

    private void SplitHorizontal_Click(object sender, RoutedEventArgs e) => SplitActive(Orientation.Horizontal);

    private void ClosePane_Click(object sender, RoutedEventArgs e) => CloseActivePane();

    private void FontSmaller_Click(object sender, RoutedEventArgs e) => AdjustFontSize(-1);

    private void FontLarger_Click(object sender, RoutedEventArgs e) => AdjustFontSize(1);

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var view = _activeTab?.Active.View;
        if (view == null)
        {
            return;
        }

        view.SetSearch(SearchBox.Text);
        UpdateSearchInfo();
    }

    private void UpdateSearchInfo()
    {
        var view = _activeTab?.Active.View;
        if (view == null)
        {
            SearchInfo.Text = "0/0";
            return;
        }

        SearchInfo.Text = view.MatchCount == 0 ? "0/0" : $"{view.ActiveMatchNumber}/{view.MatchCount}";
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _activeTab?.Active.View.FindNext((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
            UpdateSearchInfo();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CloseSearch();
            e.Handled = true;
        }
    }

    private void SearchPrev_Click(object sender, RoutedEventArgs e)
    {
        _activeTab?.Active.View.FindNext(-1);
        UpdateSearchInfo();
    }

    private void SearchNext_Click(object sender, RoutedEventArgs e)
    {
        _activeTab?.Active.View.FindNext(1);
        UpdateSearchInfo();
    }

    private void SearchClose_Click(object sender, RoutedEventArgs e) => CloseSearch();

    private void HistoryClose_Click(object sender, RoutedEventArgs e)
    {
        HistoryPanel.Visibility = Visibility.Collapsed;
        _activeTab?.Active.View.Focus();
    }

    private void HistoryList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (HistoryList.SelectedItem is not ListBoxItem item || item.Content is not string command)
        {
            return;
        }

        HistoryPanel.Visibility = Visibility.Collapsed;
        _activeTab?.Active.View.InsertCommandText(command);
        _activeTab?.Active.View.Focus();
    }

    private void BookmarkClose_Click(object sender, RoutedEventArgs e)
    {
        BookmarkPanel.Visibility = Visibility.Collapsed;
        _activeTab?.Active.View.Focus();
    }

    private void BookmarkList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (BookmarkList.SelectedItem is not ListBoxItem item || item.Tag is not Bookmark bookmark)
        {
            return;
        }

        BookmarkPanel.Visibility = Visibility.Collapsed;
        _activeTab?.Active.View.RunCommand($"cd /d \"{bookmark.ExpandedPath}\"");
        _activeTab?.Active.View.Focus();
    }

    private void BookmarkAdd_Click(object sender, RoutedEventArgs e)
    {
        var path = BookmarkPathBox.Text.Trim();
        if (path.Length == 0)
        {
            return;
        }

        path = Environment.ExpandEnvironmentVariables(path);
        string name;
        try
        {
            name = new DirectoryInfo(path).Name;
        }
        catch (Exception)
        {
            name = path;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            name = path;
        }

        _settings.Bookmarks.RemoveAll(b => string.Equals(b.ExpandedPath, path, StringComparison.OrdinalIgnoreCase));
        _settings.Bookmarks.Add(new Bookmark { Name = name, Path = path });
        _settingsService.Save(_settings);
        BookmarkPathBox.Clear();
        RefreshBookmarks();
        ShowToast($"已添加书签：{path}");
    }

    private void BookmarkDelete_Click(object sender, RoutedEventArgs e)
    {
        if (BookmarkList.SelectedItem is ListBoxItem item && item.Tag is Bookmark bookmark)
        {
            _settings.Bookmarks.Remove(bookmark);
            _settingsService.Save(_settings);
            RefreshBookmarks();
        }
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _isExiting = true;
        _updateCancellation.Cancel();
        _updateCancellation.Dispose();
        _trayIcon.Dispose();
        SaveWindowPlacement();
        _settingsService.Save(_settings);
        foreach (var leaf in _tabs.SelectMany(t => t.Root.Leaves()).ToList())
        {
            DisposePane(leaf);
        }

        _tabs.Clear();
    }

    private void SaveWindowPlacement()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.Width > 100 && bounds.Height > 100)
        {
            _settings.WindowLeft = bounds.Left;
            _settings.WindowTop = bounds.Top;
            _settings.WindowWidth = bounds.Width;
            _settings.WindowHeight = bounds.Height;
            _settings.WindowMaximized = (WindowState == WindowState.Minimized ? _restoreState : WindowState)
                == WindowState.Maximized;
        }
    }
}
