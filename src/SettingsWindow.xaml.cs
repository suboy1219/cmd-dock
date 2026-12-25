using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CmdDock.Interop;
using CmdDock.Models;
using CmdDock.Services;

namespace CmdDock;

public partial class SettingsWindow : Window
{
    private sealed class CommonCommandEditor
    {
        public required Grid Container { get; init; }
        public required TextBox CommandBox { get; init; }
        public required TextBox DescriptionBox { get; init; }
        public required CheckBox RunImmediatelyCheck { get; init; }
        public required Button MoveUpButton { get; init; }
        public required Button MoveDownButton { get; init; }
    }

    private readonly AppSettings _settings;
    private readonly StartupService _startupService = new();
    private readonly ExplorerContextMenuService _contextMenuService = new();
    private readonly List<CommonCommandEditor> _commonCommandEditors = new();
    private string _themeKey;
    private string _profileId;

    public SettingsWindow(AppSettings settings, ThemePalette theme, bool focusCommonCommands = false)
    {
        InitializeComponent();
        _settings = settings;
        _themeKey = theme.Key;
        _profileId = settings.DefaultProfile;

        FontFamilyBox.Text = settings.FontFamily;
        FontSizeBox.Text = settings.FontSize.ToString("0.#", CultureInfo.InvariantCulture);
        OpacitySlider.Value = settings.WindowOpacity;
        OpacityText.Text = $"{settings.WindowOpacity * 100:0}%";
        ScrollbackBox.Text = settings.ScrollbackLines.ToString(CultureInfo.InvariantCulture);
        CursorBlinkCheck.IsChecked = settings.CursorBlink;
        CopyOnSelectCheck.IsChecked = settings.CopyOnSelect;
        SaveTranscriptCheck.IsChecked = settings.SaveTranscripts;
        CheckForUpdatesCheck.IsChecked = settings.CheckForUpdatesOnStartup;
        try
        {
            StartWithWindowsCheck.IsChecked = _startupService.IsEnabled();
        }
        catch (Exception)
        {
            StartWithWindowsCheck.IsEnabled = false;
            StartupErrorText.Text = "无法读取开机启动项，请检查当前用户的注册表访问权限。";
            StartupErrorText.Visibility = Visibility.Visible;
        }

        RefreshContextMenuStatus();
        BuildProfileButtons();
        BuildCommonCommandEditors(settings.CommonCommands ?? CommonCommand.CreateDefaults());
        UpdateThemeButtons();

        if (focusCommonCommands)
        {
            Loaded += (_, _) =>
            {
                CommonCommandsSection.BringIntoView();
                if (_commonCommandEditors.Count > 0)
                {
                    _commonCommandEditors[0].CommandBox.Focus();
                }
            };
        }
    }

    private void BuildCommonCommandEditors(IEnumerable<CommonCommand> commands)
    {
        _commonCommandEditors.Clear();
        CommonCommandsHost.Children.Clear();
        foreach (var command in commands)
        {
            var editor = CreateCommonCommandEditor(command);
            _commonCommandEditors.Add(editor);
            CommonCommandsHost.Children.Add(editor.Container);
        }

        UpdateCommonCommandButtons();
    }

    private CommonCommandEditor CreateCommonCommandEditor(CommonCommand command)
    {
        var commandBox = new TextBox
        {
            Text = command.Command,
            ToolTip = "要插入或执行的命令",
            FontSize = 12.5,
            Padding = new Thickness(7, 4, 7, 4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var descriptionBox = new TextBox
        {
            Text = command.Description,
            ToolTip = "显示在右键菜单中的说明",
            FontSize = 12.5,
            Padding = new Thickness(7, 4, 7, 4),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var runImmediatelyCheck = new CheckBox
        {
            Content = "直接执行",
            IsChecked = command.RunImmediately,
            ToolTip = "勾选后点击菜单会立即运行命令，否则只插入到提示符",
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var moveUpButton = CreateCommandActionButton("↑", "上移");
        var moveDownButton = CreateCommandActionButton("↓", "下移");
        var deleteButton = CreateCommandActionButton("✕", "删除");

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        actions.Children.Add(moveUpButton);
        actions.Children.Add(moveDownButton);
        actions.Children.Add(deleteButton);

        var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });

        Grid.SetColumn(commandBox, 0);
        row.Children.Add(commandBox);
        Grid.SetColumn(descriptionBox, 2);
        row.Children.Add(descriptionBox);
        Grid.SetColumn(runImmediatelyCheck, 4);
        row.Children.Add(runImmediatelyCheck);
        Grid.SetColumn(actions, 6);
        row.Children.Add(actions);

        var editor = new CommonCommandEditor
        {
            Container = row,
            CommandBox = commandBox,
            DescriptionBox = descriptionBox,
            RunImmediatelyCheck = runImmediatelyCheck,
            MoveUpButton = moveUpButton,
            MoveDownButton = moveDownButton,
        };
        moveUpButton.Click += (_, _) => MoveCommonCommand(editor, -1);
        moveDownButton.Click += (_, _) => MoveCommonCommand(editor, 1);
        deleteButton.Click += (_, _) => RemoveCommonCommand(editor);
        return editor;
    }

    private Button CreateCommandActionButton(string content, string toolTip) => new()
    {
        Content = content,
        ToolTip = toolTip,
        Style = (Style)FindResource("PillButton"),
        Padding = new Thickness(5, 3, 5, 3),
        Margin = new Thickness(2, 0, 0, 0),
        MinWidth = 26,
        FontSize = 11.5,
    };

    private void AddCommonCommand_Click(object sender, RoutedEventArgs e)
    {
        var editor = CreateCommonCommandEditor(new CommonCommand());
        _commonCommandEditors.Add(editor);
        CommonCommandsHost.Children.Add(editor.Container);
        UpdateCommonCommandButtons();
        editor.CommandBox.Focus();
    }

    private void RestoreDefaultCommands_Click(object sender, RoutedEventArgs e)
    {
        BuildCommonCommandEditors(CommonCommand.CreateDefaults());
    }

    private void RemoveCommonCommand(CommonCommandEditor editor)
    {
        if (!_commonCommandEditors.Remove(editor))
        {
            return;
        }

        CommonCommandsHost.Children.Remove(editor.Container);
        UpdateCommonCommandButtons();
    }

    private void MoveCommonCommand(CommonCommandEditor editor, int delta)
    {
        var index = _commonCommandEditors.IndexOf(editor);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _commonCommandEditors.Count)
        {
            return;
        }

        _commonCommandEditors.RemoveAt(index);
        _commonCommandEditors.Insert(target, editor);
        CommonCommandsHost.Children.Remove(editor.Container);
        CommonCommandsHost.Children.Insert(target, editor.Container);
        UpdateCommonCommandButtons();
    }

    private void UpdateCommonCommandButtons()
    {
        for (var i = 0; i < _commonCommandEditors.Count; i++)
        {
            var editor = _commonCommandEditors[i];
            editor.MoveUpButton.IsEnabled = i > 0;
            editor.MoveUpButton.Opacity = i > 0 ? 1 : 0.35;
            editor.MoveDownButton.IsEnabled = i < _commonCommandEditors.Count - 1;
            editor.MoveDownButton.Opacity = i < _commonCommandEditors.Count - 1 ? 1 : 0.35;
        }

        CommonCommandsEmptyText.Visibility = _commonCommandEditors.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void RefreshContextMenuStatus()
    {
        try
        {
            var status = _contextMenuService.GetStatus();
            ContextMenuStatusText.Text = status switch
            {
                ExplorerContextMenuStatus.Installed => "已添加到右键菜单（当前用户）",
                ExplorerContextMenuStatus.NeedsRepair => "菜单注册不完整或程序位置已变更，请重新添加。",
                _ => "尚未添加到右键菜单",
            };
            InstallContextMenuButton.Content = status == ExplorerContextMenuStatus.NotInstalled
                ? "添加到右键菜单" : "重新添加右键菜单";
            UninstallContextMenuButton.IsEnabled = status != ExplorerContextMenuStatus.NotInstalled;
        }
        catch (Exception)
        {
            ContextMenuStatusText.Text = "无法读取右键菜单状态。";
            ContextMenuErrorText.Text = "请检查程序位置和当前用户的注册表访问权限后重试。";
            ContextMenuErrorText.Visibility = Visibility.Visible;
            UninstallContextMenuButton.IsEnabled = true;
        }
    }

    private void InstallContextMenu_Click(object sender, RoutedEventArgs e) => ChangeContextMenu(install: true);

    private void UninstallContextMenu_Click(object sender, RoutedEventArgs e) => ChangeContextMenu(install: false);

    private void ChangeContextMenu(bool install)
    {
        ContextMenuErrorText.Visibility = Visibility.Collapsed;
        try
        {
            if (install)
            {
                _contextMenuService.Install();
            }
            else
            {
                _contextMenuService.Uninstall();
            }

            RefreshContextMenuStatus();
        }
        catch (Exception)
        {
            RefreshContextMenuStatus();
            ContextMenuErrorText.Text = install
                ? "添加失败，请确认程序仍在原位置，并检查当前用户的注册表访问权限后重试。"
                : "移除失败，请检查当前用户的注册表访问权限后重试。";
            ContextMenuErrorText.Visibility = Visibility.Visible;
        }
    }

    private void BuildProfileButtons()
    {
        ProfileComboHost.Children.Clear();
        foreach (var profile in _settings.Profiles)
        {
            var button = new Button
            {
                Content = profile.Id switch
                {
                    "cmd" => "CMD",
                    "powershell" => "PS",
                    "pwsh" => "P7",
                    _ => profile.Badge,
                },
                ToolTip = profile.Name,
                Style = (Style)FindResource("PillButton"),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(0, 0, 4, 0),
                Tag = profile.Id,
            };
            button.Click += (_, _) =>
            {
                _profileId = profile.Id;
                UpdateProfileButtons();
            };
            ProfileComboHost.Children.Add(button);
        }

        UpdateProfileButtons();
    }

    private void UpdateProfileButtons()
    {
        foreach (var child in ProfileComboHost.Children.OfType<Button>())
        {
            var active = string.Equals(child.Tag as string, _profileId, StringComparison.Ordinal);
            child.Background = active
                ? (Brush)FindResource("AccentSoftBrush")
                : (Brush)FindResource("WindowBrush");
            child.BorderBrush = active
                ? (Brush)FindResource("AccentBrush")
                : (Brush)FindResource("BorderBrush");
        }
    }

    private void UpdateThemeButtons()
    {
        Highlight(ThemeDarkButton, _themeKey == "dark");
        Highlight(ThemeLightButton, _themeKey == "light");
        Highlight(ThemeContrastButton, _themeKey == "contrast");
    }

    private void Highlight(Button button, bool active)
    {
        button.Background = active
            ? (Brush)FindResource("AccentSoftBrush")
            : (Brush)FindResource("PanelBrush");
        button.BorderBrush = active
            ? (Brush)FindResource("AccentBrush")
            : (Brush)FindResource("BorderBrush");
    }

    private void ThemeDark_Click(object sender, RoutedEventArgs e)
    {
        _themeKey = "dark";
        UpdateThemeButtons();
    }

    private void ThemeLight_Click(object sender, RoutedEventArgs e)
    {
        _themeKey = "light";
        UpdateThemeButtons();
    }

    private void ThemeContrast_Click(object sender, RoutedEventArgs e)
    {
        _themeKey = "contrast";
        UpdateThemeButtons();
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (OpacityText != null)
        {
            OpacityText.Text = $"{e.NewValue * 100:0}%";
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            WindowDrag.Begin(this);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(FontSizeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fontSize)
            && !double.TryParse(FontSizeBox.Text, out fontSize))
        {
            ShowError("字号需要是数字");
            return;
        }

        if (!int.TryParse(ScrollbackBox.Text, out var scrollback))
        {
            ShowError("回滚行数需要是整数");
            return;
        }

        var commonCommands = new List<CommonCommand>();
        foreach (var editor in _commonCommandEditors)
        {
            var command = editor.CommandBox.Text;
            if (string.IsNullOrWhiteSpace(command))
            {
                if (!string.IsNullOrWhiteSpace(editor.DescriptionBox.Text))
                {
                    ShowError("常用命令的命令内容不能为空");
                    editor.CommandBox.Focus();
                    return;
                }

                continue;
            }

            commonCommands.Add(new CommonCommand
            {
                Command = command,
                Description = editor.DescriptionBox.Text.Trim(),
                RunImmediately = editor.RunImmediatelyCheck.IsChecked == true,
            });
        }

        if (StartWithWindowsCheck.IsEnabled)
        {
            try
            {
                _startupService.SetEnabled(StartWithWindowsCheck.IsChecked == true);
            }
            catch (Exception)
            {
                StartupErrorText.Text = "无法保存开机启动项，请检查程序位置和注册表访问权限后重试。";
                StartupErrorText.Visibility = Visibility.Visible;
                StartWithWindowsCheck.BringIntoView();
                return;
            }
        }

        _settings.Theme = _themeKey;
        _settings.FontFamily = string.IsNullOrWhiteSpace(FontFamilyBox.Text)
            ? "Cascadia Mono, Consolas, Microsoft YaHei UI"
            : FontFamilyBox.Text.Trim();
        _settings.FontSize = Math.Clamp(fontSize, 9, 36);
        _settings.WindowOpacity = Math.Clamp(OpacitySlider.Value, 0.55, 1.0);
        _settings.ScrollbackLines = Math.Clamp(scrollback, 500, 50000);
        _settings.CursorBlink = CursorBlinkCheck.IsChecked == true;
        _settings.CopyOnSelect = CopyOnSelectCheck.IsChecked == true;
        _settings.SaveTranscripts = SaveTranscriptCheck.IsChecked == true;
        _settings.CheckForUpdatesOnStartup = CheckForUpdatesCheck.IsChecked == true;
        _settings.DefaultProfile = _profileId;
        _settings.CommonCommands = commonCommands;
        DialogResult = true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
