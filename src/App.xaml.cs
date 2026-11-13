using System.Windows;
using System.Windows.Threading;
using CmdDock.Models;
using CmdDock.Services;

namespace CmdDock;

public partial class App : System.Windows.Application
{
    private SettingsService? _settingsService;
    private AppSettings? _settings;

    public static SettingsService SettingsService { get; private set; } = null!;
    public static AppSettings Settings { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;

        _settingsService = new SettingsService();
        _settings = _settingsService.Load();
        SettingsService = _settingsService;
        Settings = _settings;

        var startupDirectory = StartupOptions.ParseDirectory(e.Args);
        var window = new MainWindow(_settingsService, _settings, startupDirectory);
        MainWindow = window;
        window.Show();
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            e.Exception.Message,
            "CmdDock 遇到错误",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}
