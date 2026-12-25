using System.Text.Json.Serialization;

namespace CmdDock.Models;

public sealed class ShellProfile
{
    public string Id { get; set; } = "cmd";
    public string Name { get; set; } = "命令提示符";
    public string CommandLine { get; set; } = "cmd.exe /d";
    public string WorkingDirectory { get; set; } = "%USERPROFILE%";
    public string Badge { get; set; } = "C:";

    [JsonIgnore]
    public string ExpandedWorkingDirectory
    {
        get
        {
            var value = Environment.ExpandEnvironmentVariables(WorkingDirectory);
            return Directory.Exists(value) ? value : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
    }

    public string GetCommandLine() => CommandLine;

    public ShellProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        CommandLine = CommandLine,
        WorkingDirectory = WorkingDirectory,
        Badge = Badge,
    };
}

public sealed class Bookmark
{
    public string Name { get; set; } = "新书签";
    public string Path { get; set; } = "%USERPROFILE%";

    [JsonIgnore]
    public string ExpandedPath => Environment.ExpandEnvironmentVariables(Path);
}

public sealed class CommonCommand
{
    public string Command { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool RunImmediately { get; set; }

    [JsonIgnore]
    public string MenuHeader
    {
        get
        {
            var command = Command.Replace('\r', ' ').Replace('\n', ' ').TrimEnd();
            var description = Description.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return description.Length == 0 ? command : $"{command}   {description}";
        }
    }

    public CommonCommand Clone() => new()
    {
        Command = Command,
        Description = Description,
        RunImmediately = RunImmediately,
    };

    public static List<CommonCommand> CreateDefaults() => new()
    {
        new() { Command = "dir", Description = "列出当前目录" },
        new() { Command = "cd ..", Description = "返回上级目录" },
        new() { Command = "tree", Description = "显示目录树" },
        new() { Command = "ipconfig", Description = "查看网络配置" },
        new() { Command = "ping ", Description = "测试网络连通" },
        new() { Command = "netstat -ano", Description = "查看端口占用" },
        new() { Command = "tasklist", Description = "查看进程列表" },
        new() { Command = "cls", Description = "清屏", RunImmediately = true },
    };
}

public sealed class AppSettings
{
    public string FontFamily { get; set; } = "Cascadia Mono, Consolas, Microsoft YaHei UI, Segoe UI Emoji";
    public double FontSize { get; set; } = 15;
    public string Theme { get; set; } = "dark";
    public double WindowOpacity { get; set; } = 1.0;
    public int ScrollbackLines { get; set; } = 5000;
    public bool CursorBlink { get; set; } = true;
    public bool CopyOnSelect { get; set; }
    public bool SaveTranscripts { get; set; } = true;
    public bool RestoreWindow { get; set; } = true;
    public bool CheckForUpdatesOnStartup { get; set; } = true;
    public string DefaultProfile { get; set; } = "cmd";
    public List<ShellProfile> Profiles { get; set; } = new();
    public List<Bookmark> Bookmarks { get; set; } = new();
    public List<CommonCommand>? CommonCommands { get; set; }

    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 1180;
    public double WindowHeight { get; set; } = 720;
    public bool WindowMaximized { get; set; }

    public void EnsureDefaults()
    {
        if (Profiles.Count == 0)
        {
            Profiles.Add(new ShellProfile
            {
                Id = "cmd",
                Name = "命令提示符",
                CommandLine = "cmd.exe /d",
                Badge = "C:",
            });
            Profiles.Add(new ShellProfile
            {
                Id = "powershell",
                Name = "Windows PowerShell",
                CommandLine = "powershell.exe -NoLogo",
                Badge = "PS",
            });

            var pwsh = ShellLocator.FindOnPath("pwsh.exe");
            if (pwsh != null)
            {
                Profiles.Add(new ShellProfile
                {
                    Id = "pwsh",
                    Name = "PowerShell 7",
                    CommandLine = "pwsh.exe -NoLogo",
                    Badge = "P7",
                });
            }
        }

        if (string.IsNullOrWhiteSpace(DefaultProfile) || Profiles.All(p => p.Id != DefaultProfile))
        {
            DefaultProfile = Profiles[0].Id;
        }

        FontSize = Math.Clamp(FontSize, 9, 40);
        WindowOpacity = Math.Clamp(WindowOpacity, 0.55, 1.0);
        ScrollbackLines = Math.Clamp(ScrollbackLines, 500, 50000);
        if (Bookmarks.Count == 0)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Bookmarks.Add(new Bookmark { Name = "用户目录", Path = home });
            Bookmarks.Add(new Bookmark { Name = "桌面", Path = Path.Combine(home, "Desktop") });
            Bookmarks.Add(new Bookmark { Name = "D 盘", Path = @"D:\" });
        }

        if (CommonCommands == null)
        {
            CommonCommands = CommonCommand.CreateDefaults();
        }
        else
        {
            CommonCommands.RemoveAll(c => c == null || string.IsNullOrWhiteSpace(c.Command));
        }
    }
}

public static class ShellLocator
{
    public static string? FindOnPath(string executable)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (var part in path.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(part.Trim(), executable);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (Exception)
            {
            }
        }

        return null;
    }
}
