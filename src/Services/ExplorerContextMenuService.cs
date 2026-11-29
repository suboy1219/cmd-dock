using Microsoft.Win32;

namespace CmdDock.Services;

public enum ExplorerContextMenuStatus
{
    NotInstalled,
    Installed,
    NeedsRepair,
}

public sealed class ExplorerContextMenuService
{
    private const string MenuName = "CmdDockHere";
    private const string MenuLabel = "在此目录下创建cmd";
    private static readonly string[] MenuRoots = [@"Directory\Background", "Directory", "Drive"];
    private readonly string _classesPath;
    private readonly string? _executablePath;

    public ExplorerContextMenuService(string classesPath = @"Software\Classes", string? executablePath = null)
    {
        _classesPath = classesPath;
        _executablePath = executablePath;
    }

    public ExplorerContextMenuStatus GetStatus()
    {
        var installed = 0;
        var exists = false;
        var executable = GetExecutablePath();
        foreach (var root in MenuRoots)
        {
            using var key = Registry.CurrentUser.OpenSubKey(GetMenuPath(root));
            using var commandKey = key?.OpenSubKey("command");
            exists |= key != null;
            if (key?.GetValue("") as string == MenuLabel
                && string.Equals(commandKey?.GetValue("") as string, GetCommand(executable), StringComparison.OrdinalIgnoreCase)
                && string.Equals(key?.GetValue("Icon") as string, GetIcon(executable), StringComparison.OrdinalIgnoreCase))
            {
                installed++;
            }
        }

        return installed == MenuRoots.Length ? ExplorerContextMenuStatus.Installed
            : exists ? ExplorerContextMenuStatus.NeedsRepair
            : ExplorerContextMenuStatus.NotInstalled;
    }

    public void Install()
    {
        var executable = GetExecutablePath();
        if (!File.Exists(executable))
        {
            throw new InvalidOperationException("找不到 CmdDock.exe，请将程序放在固定位置后重试。");
        }

        foreach (var root in MenuRoots)
        {
            using var key = Registry.CurrentUser.CreateSubKey(GetMenuPath(root), writable: true);
            key.SetValue("", MenuLabel, RegistryValueKind.String);
            key.SetValue("Icon", GetIcon(executable), RegistryValueKind.String);
            key.SetValue("Position", "Top", RegistryValueKind.String);
            using var commandKey = key.CreateSubKey("command", writable: true);
            commandKey.SetValue("", GetCommand(executable), RegistryValueKind.String);
        }
    }

    public void Uninstall()
    {
        foreach (var root in MenuRoots)
        {
            Registry.CurrentUser.DeleteSubKeyTree(GetMenuPath(root), throwOnMissingSubKey: false);
        }
    }

    private string GetMenuPath(string root) => $@"{_classesPath}\{root}\shell\{MenuName}";

    // Appending \. keeps a drive root's trailing backslash from escaping the closing quote.
    private static string GetCommand(string executable) => $"\"{executable}\" --directory \"%V\\.\"";

    private static string GetIcon(string executable) => $"\"{executable}\",0";

    private string GetExecutablePath()
    {
        var executable = _executablePath ?? Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            throw new InvalidOperationException("无法确定程序位置，请使用 CmdDock.exe 添加右键菜单。");
        }

        if (string.Equals(Path.GetFileName(executable), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            executable = Path.Combine(AppContext.BaseDirectory, "CmdDock.exe");
        }

        return Path.GetFullPath(executable);
    }
}
