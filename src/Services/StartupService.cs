using Microsoft.Win32;

namespace CmdDock.Services;

public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CmdDock";
    private readonly string _registryPath;

    public StartupService(string registryPath = RunKeyPath)
    {
        _registryPath = registryPath;
    }

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_registryPath);
        return key?.GetValue(ValueName) is string command && !string.IsNullOrWhiteSpace(command);
    }

    public void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            using var key = Registry.CurrentUser.OpenSubKey(_registryPath, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new InvalidOperationException("无法确定程序位置，请使用 CmdDock.exe 启用开机启动。");
        }

        var command = $"\"{executablePath}\"";
        if (string.Equals(Path.GetFileName(executablePath), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            var assemblyPath = Path.Combine(AppContext.BaseDirectory, "CmdDock.dll");
            if (!File.Exists(assemblyPath))
            {
                throw new InvalidOperationException("无法确定程序位置，请使用 CmdDock.exe 启用开机启动。");
            }

            command += $" \"{assemblyPath}\"";
        }

        using var startupKey = Registry.CurrentUser.CreateSubKey(_registryPath, writable: true);
        startupKey.SetValue(ValueName, command, RegistryValueKind.String);
    }
}
