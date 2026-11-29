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
    private readonly AppSettings _settings;
    private readonly StartupService _startupService = new();
    private readonly ExplorerContextMenuService _contextMenuService = new();
    private string _themeKey;
    private string _profileId;

    public SettingsWindow(AppSettings settings, ThemePalette theme)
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
        UpdateThemeButtons();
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
