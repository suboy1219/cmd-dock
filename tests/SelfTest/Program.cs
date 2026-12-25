using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Threading;
using CmdDock.Interop;
using CmdDock.Models;
using CmdDock.Services;
using CmdDock.Terminal;
using Microsoft.Win32;

namespace CmdDock.SelfTest;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.WriteLine("CmdDock 自测");
        Console.WriteLine("============");

        TestPlainText();
        TestLineFeedAndScrollback();
        TestCursorPositioning();
        TestColors();
        TestWideCharacters();
        TestErase();
        TestScrollRegion();
        TestAlternateScreen();
        TestAutowrap();
        TestSearch();
        TestTabAndBackspace();
        TestSessionQueries();
        TestStartupOptions();
        TestStartupRegistration();
        TestCommonCommands();
        TestUpdatesAsync().GetAwaiter().GetResult();
        TestExplorerContextMenu();
        TestConPtyOneShot();
        TestConPtyInteractive();

        Console.WriteLine();
        Console.WriteLine($"通过 {_passed}，失败 {_failed}");
        return _failed == 0 ? 0 : 1;
    }

    private static void TestStartupRegistration()
    {
        Console.WriteLine("开机启动项");
        // Use an isolated key so the real Windows startup configuration stays untouched.
        var registryPath = @"Software\CmdDock\SelfTest-" + Guid.NewGuid().ToString("N");
        try
        {
            var startup = new StartupService(registryPath);
            Check("启动项不存在时为关闭", !startup.IsEnabled());
            startup.SetEnabled(false);
            Check("重复关闭不存在的启动项", !startup.IsEnabled());

            using (var key = Registry.CurrentUser.CreateSubKey(registryPath))
            {
                key.SetValue("OtherApp", "keep");
            }

            startup.SetEnabled(true);
            Check("启用后能读取状态", startup.IsEnabled());
            using (var key = Registry.CurrentUser.OpenSubKey(registryPath))
            {
                var command = key?.GetValue("CmdDock") as string;
                Check("启动命令包含带引号的程序路径", command == $"\"{Environment.ProcessPath}\"", command);
            }

            startup.SetEnabled(true);
            startup.SetEnabled(false);
            Check("关闭后移除启动项", !startup.IsEnabled());
            using (var key = Registry.CurrentUser.OpenSubKey(registryPath))
            {
                Check("保留其他启动项", key?.GetValue("OtherApp") as string == "keep");
            }
        }
        catch (Exception ex)
        {
            Check("启动项读写", false, ex.Message);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(registryPath, throwOnMissingSubKey: false);
        }
    }

    private static void TestCommonCommands()
    {
        Console.WriteLine("常用命令");
        var oldSettings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!;
        oldSettings.EnsureDefaults();
        Check("旧配置补齐默认常用命令", oldSettings.CommonCommands?.Count == 8,
            oldSettings.CommonCommands?.Count.ToString());
        Check("默认清屏命令直接执行", oldSettings.CommonCommands?.Any(c =>
            c.Command == "cls" && c.Description == "清屏" && c.RunImmediately) == true);

        var cleared = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("""{"CommonCommands":[]}""")!;
        cleared.EnsureDefaults();
        Check("清空常用命令后保留空列表", cleared.CommonCommands?.Count == 0,
            cleared.CommonCommands?.Count.ToString());

        var custom = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            """{"CommonCommands":[{"Command":"echo hello","Description":"打招呼","RunImmediately":false},{"Command":"cls","Description":"清屏","RunImmediately":true}]}""")!;
        custom.EnsureDefaults();
        Check("读取自定义常用命令", custom.CommonCommands?.Count == 2
            && custom.CommonCommands[0].Command == "echo hello"
            && custom.CommonCommands[0].Description == "打招呼"
            && !custom.CommonCommands[0].RunImmediately
            && custom.CommonCommands[1].RunImmediately);
        Check("菜单标题包含命令和说明", custom.CommonCommands?[0].MenuHeader == "echo hello   打招呼",
            custom.CommonCommands?[0].MenuHeader);
        var cloned = custom.CommonCommands![0].Clone();
        cloned.Command = "changed";
        Check("常用命令克隆彼此独立", custom.CommonCommands[0].Command == "echo hello" && cloned.Command == "changed");

        var invalid = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            """{"CommonCommands":[{"Command":"   ","Description":"无效"},{"Command":"dir"}]}""")!;
        invalid.EnsureDefaults();
        Check("忽略缺少命令的条目", invalid.CommonCommands?.Count == 1 && invalid.CommonCommands[0].Command == "dir",
            invalid.CommonCommands?.Count.ToString());
    }

    private static async Task TestUpdatesAsync()
    {
        Console.WriteLine("更新检测（模拟 GitHub 响应，不访问网络）");
        using var handler = new ReleaseHandler();
        using var client = new HttpClient(handler);
        var service = new UpdateService(client);

        handler.Body = """{"tag_name":"v9999.0.0","draft":false,"prerelease":false}""";
        var newer = await service.CheckAsync();
        Check("识别新正式版", newer?.IsUpdateAvailable == true);
        Check("请求官方 latest API 且携带客户端标识", handler.RequestUri ==
            "https://api.github.com/repos/suboy1219/cmd-dock/releases/latest" && handler.HasHeaders);
        Check("下载链接指向对应发布页", newer?.ReleaseUrl == UpdateService.ProjectUrl + "/releases/tag/v9999.0.0");

        handler.Body = $"{{\"tag_name\":\"v{UpdateService.CurrentVersion.ToString(3)}\"}}";
        var same = await service.CheckAsync();
        Check("当前三段版本与四段程序集版本一致", same != null && !same.IsUpdateAvailable);

        handler.Body = """{"tag_name":"V0.1.0+build.42"}""";
        var older = await service.CheckAsync();
        Check("忽略构建元数据且不提示降级", older != null && !older.IsUpdateAvailable
            && older.LatestVersion == new Version(0, 1, 0, 0));
        Check("版本按数值比较", new UpdateCheckResult(new Version(1, 9, 0, 0), new Version(1, 10, 0, 0), "v1.10.0").IsUpdateAvailable);

        handler.Body = """{"tag_name":"v9999.0.0-beta.1","prerelease":true}""";
        Check("不推送预发布版", await service.CheckAsync() == null);
        handler.Body = """{"tag_name":"v9999.0.0","draft":true}""";
        Check("不推送草稿", await service.CheckAsync() == null);

        handler.StatusCode = HttpStatusCode.NotFound;
        Check("尚无正式版时返回空结果", await service.CheckAsync() == null);
        handler.StatusCode = HttpStatusCode.Forbidden;
        await CheckUpdateErrorAsync<HttpRequestException>("GitHub 限流不误报为最新版本", service);
        handler.StatusCode = HttpStatusCode.OK;
        handler.Body = """{"tag_name":"invalid"}""";
        await CheckUpdateErrorAsync<System.Text.Json.JsonException>("拒绝无效版本号", service);
        handler.Body = """{"tag_name":"v9999.0.0-beta.1"}""";
        await CheckUpdateErrorAsync<System.Text.Json.JsonException>("未标记的预发布标签不当作正式版", service);
        handler.Body = "{}";
        await CheckUpdateErrorAsync<System.Text.Json.JsonException>("缺少版本号不误报为最新版本", service);
        handler.Body = "not json";
        await CheckUpdateErrorAsync<System.Text.Json.JsonException>("响应损坏可识别", service);
        handler.Body = "null";
        await CheckUpdateErrorAsync<System.Text.Json.JsonException>("空响应可识别", service);

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await CheckUpdateErrorAsync<OperationCanceledException>("关闭应用时可取消检查", service, cancellation.Token);
        handler.Failure = new HttpRequestException("offline");
        await CheckUpdateErrorAsync<HttpRequestException>("网络断开可识别", service);
        handler.Failure = new TaskCanceledException("timeout");
        await CheckUpdateErrorAsync<OperationCanceledException>("请求超时可识别", service);

        var oldSettings = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}");
        Check("旧配置默认启用启动更新检测", oldSettings?.CheckForUpdatesOnStartup == true);
        var settingsJson = System.Text.Json.JsonSerializer.Serialize(new { CheckForUpdatesOnStartup = false });
        Check("保留关闭更新检测的设置", System.Text.Json.JsonSerializer.Deserialize<AppSettings>(settingsJson)?.CheckForUpdatesOnStartup == false);
    }

    private static async Task CheckUpdateErrorAsync<T>(string name, UpdateService service,
        CancellationToken cancellationToken = default) where T : Exception
    {
        try
        {
            await service.CheckAsync(cancellationToken);
            Check(name, false, "未返回预期错误");
        }
        catch (T)
        {
            Check(name, true);
        }
        catch (Exception ex)
        {
            Check(name, false, ex.GetType().Name);
        }
    }

    private sealed class ReleaseHandler : HttpMessageHandler
    {
        public HttpStatusCode StatusCode { get; set; } = HttpStatusCode.OK;
        public string Body { get; set; } = "{}";
        public string? RequestUri { get; private set; }
        public bool HasHeaders { get; private set; }
        public Exception? Failure { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Failure != null)
            {
                return Task.FromException<HttpResponseMessage>(Failure);
            }

            RequestUri = request.RequestUri?.AbsoluteUri;
            HasHeaders = request.Headers.UserAgent.ToString().StartsWith("CmdDock/", StringComparison.Ordinal)
                && request.Headers.Accept.ToString() == "application/vnd.github+json";
            return Task.FromResult(new HttpResponseMessage(StatusCode) { Content = new StringContent(Body) });
        }
    }

    private static void TestExplorerContextMenu()
    {
        Console.WriteLine("资源管理器右键菜单");
        var registryPath = @"Software\CmdDock\SelfTest-" + Guid.NewGuid().ToString("N");
        var directory = Path.Combine(Path.GetTempPath(), "CmdDock 右键测试 " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var executable = Path.Combine(directory, "CmdDock.exe");
        File.WriteAllText(executable, "test");
        var menu = new ExplorerContextMenuService(registryPath, executable);
        string[] roots = [@"Directory\Background", "Directory", "Drive"];
        try
        {
            Check("菜单不存在时显示未添加", menu.GetStatus() == ExplorerContextMenuStatus.NotInstalled);
            menu.Uninstall();
            Check("重复移除不存在的菜单", menu.GetStatus() == ExplorerContextMenuStatus.NotInstalled);
            using (var other = Registry.CurrentUser.CreateSubKey(registryPath + @"\Directory\shell\OtherApp"))
            {
                other.SetValue("", "keep");
            }

            menu.Install();
            Check("添加后显示已添加", menu.GetStatus() == ExplorerContextMenuStatus.Installed);
            foreach (var root in roots)
            {
                using var key = Registry.CurrentUser.OpenSubKey(registryPath + @"\" + root + @"\shell\CmdDockHere");
                using var command = key?.OpenSubKey("command");
                Check(root + " 菜单标题和图标", key?.GetValue("") as string == "在此目录下创建cmd"
                    && key.GetValue("Icon") as string == $"\"{executable}\",0");
                Check(root + " 命令支持空格、中文和磁盘根目录",
                    command?.GetValue("") as string == $"\"{executable}\" --directory \"%V\\.\"");
            }

            Registry.CurrentUser.DeleteSubKeyTree(registryPath + @"\Drive\shell\CmdDockHere");
            Check("缺失部分菜单时提示修复", menu.GetStatus() == ExplorerContextMenuStatus.NeedsRepair);
            menu.Install();
            Check("重新添加修复缺失菜单", menu.GetStatus() == ExplorerContextMenuStatus.Installed);

            var movedExecutable = Path.Combine(directory, "Moved CmdDock.exe");
            File.WriteAllText(movedExecutable, "test");
            var movedMenu = new ExplorerContextMenuService(registryPath, movedExecutable);
            Check("移动程序后提示重新添加", movedMenu.GetStatus() == ExplorerContextMenuStatus.NeedsRepair);
            movedMenu.Install();
            Check("重新添加更新程序路径", movedMenu.GetStatus() == ExplorerContextMenuStatus.Installed
                && menu.GetStatus() == ExplorerContextMenuStatus.NeedsRepair);

            var missingMenu = new ExplorerContextMenuService(registryPath, Path.Combine(directory, "missing.exe"));
            var rejectedMissingExecutable = false;
            try
            {
                missingMenu.Install();
            }
            catch (InvalidOperationException)
            {
                rejectedMissingExecutable = true;
            }
            Check("拒绝注册不存在的程序并保留原菜单", rejectedMissingExecutable
                && movedMenu.GetStatus() == ExplorerContextMenuStatus.Installed);

            menu.Uninstall();
            Check("移除后所有菜单均不存在", roots.All(root =>
            {
                using var key = Registry.CurrentUser.OpenSubKey(registryPath + @"\" + root + @"\shell\CmdDockHere");
                return key == null;
            }));
            using var otherKey = Registry.CurrentUser.OpenSubKey(registryPath + @"\Directory\shell\OtherApp");
            Check("移除时保留其他应用菜单", otherKey?.GetValue("") as string == "keep");
        }
        catch (Exception ex)
        {
            Check("右键菜单读写", false, ex.Message);
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(registryPath, throwOnMissingSubKey: false);
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void Check(string name, bool condition, string? detail = null)
    {
        if (condition)
        {
            _passed++;
            Console.WriteLine($"  [PASS] {name}");
        }
        else
        {
            _failed++;
            Console.WriteLine($"  [FAIL] {name}{(detail == null ? "" : " -> " + detail)}");
        }
    }

    private static void TestPlainText()
    {
        Console.WriteLine("基础文本");
        var buffer = new TerminalBuffer(40, 10);
        var parser = new AnsiParser(buffer);
        parser.Feed("hello");
        Check("写入 hello", buffer.GetLineText(0) == "hello", buffer.GetLineText(0));
        Check("光标前移 5", buffer.CursorX == 5, buffer.CursorX.ToString());
    }

    private static void TestLineFeedAndScrollback()
    {
        Console.WriteLine("换行与回滚");
        var buffer = new TerminalBuffer(20, 3, 100);
        var parser = new AnsiParser(buffer);
        parser.Feed("a\r\nb\r\nc\r\nd\r\ne");
        Check("末尾行为 e", buffer.GetLineText(4) == "e",
            $"{buffer.GetLineText(0)}|{buffer.GetLineText(1)}|{buffer.GetLineText(2)}|{buffer.GetLineText(3)}|{buffer.GetLineText(4)}");
        Check("回滚区有 2 行", buffer.ScrollbackCount == 2, buffer.ScrollbackCount.ToString());
        Check("总行数正确", buffer.TotalLineCount == 5, buffer.TotalLineCount.ToString());
        Check("回滚首行是 a", buffer.GetLineText(0) == "a", buffer.GetLineText(0));
    }

    private static void TestCursorPositioning()
    {
        Console.WriteLine("光标定位");
        var buffer = new TerminalBuffer(30, 10);
        var parser = new AnsiParser(buffer);
        parser.Feed("\u001b[5;10HX");
        Check("CUP 定位到 5 行 10 列", buffer.CursorY == 4 && buffer.CursorX == 10,
            $"{buffer.CursorY},{buffer.CursorX}");
        Check("X 写入正确位置", buffer.GetLine(4).Cells[9].Text == "X", buffer.GetLine(4).Cells[9].Text);
        parser.Feed("\u001b[2AX");
        Check("CUU 上移两行", buffer.GetLine(2).Cells[10].Text == "X");
    }

    private static void TestColors()
    {
        Console.WriteLine("颜色与样式");
        var buffer = new TerminalBuffer(20, 5);
        var parser = new AnsiParser(buffer);
        parser.Feed("\u001b[31mR\u001b[0mN\u001b[1;44mB\u001b[0m");
        var red = buffer.GetLine(0).Cells[0];
        var normal = buffer.GetLine(0).Cells[1];
        var bold = buffer.GetLine(0).Cells[2];
        Check("红色前景", red.Fg == TerminalPalette.Standard[1], red.Fg.ToString("X8"));
        Check("重置前景", normal.Fg == 0, normal.Fg.ToString("X8"));
        Check("粗体 + 蓝色背景", bold.Style.HasFlag(CellStyle.Bold) && bold.Bg == TerminalPalette.Standard[4],
            $"{bold.Style} {bold.Bg:X8}");
        parser.Feed("\u001b[38;2;10;20;30mT");
        var trueColor = buffer.GetLine(0).Cells[3];
        Check("真彩色", trueColor.Fg == 0xFF0A141E, trueColor.Fg.ToString("X8"));
    }

    private static void TestWideCharacters()
    {
        Console.WriteLine("宽字符");
        var buffer = new TerminalBuffer(20, 5);
        var parser = new AnsiParser(buffer);
        parser.Feed("中文ab");
        var line = buffer.GetLine(0);
        Check("中文占用两格", line.Cells[0].Style.HasFlag(CellStyle.Wide)
            && line.Cells[1].Style.HasFlag(CellStyle.WideTail));
        Check("ab 从第 5 列开始", line.Cells[4].Text == "a" && line.Cells[5].Text == "b",
            $"{line.Cells[4].Text}|{line.Cells[5].Text}");
        Check("光标在第 6 列", buffer.CursorX == 6, buffer.CursorX.ToString());
        Check("文本提取正确", buffer.GetLineText(0) == "中文ab", buffer.GetLineText(0));
    }

    private static void TestErase()
    {
        Console.WriteLine("擦除");
        var buffer = new TerminalBuffer(20, 5);
        var parser = new AnsiParser(buffer);
        parser.Feed("abcdef\u001b[3G\u001b[K");
        Check("EL0 擦到行尾", buffer.GetLineText(0) == "ab", buffer.GetLineText(0));
        parser.Feed("\u001b[1;1H\u001b[2K");
        Check("EL2 清整行", buffer.GetLineText(0) == "", "[" + buffer.GetLineText(0) + "]");
        parser.Feed("x\r\ny\r\nz\u001b[2J");
        Check("ED2 清屏", buffer.GetLineText(0) == "" && buffer.GetLineText(1) == "");
    }

    private static void TestScrollRegion()
    {
        Console.WriteLine("滚动区域");
        var buffer = new TerminalBuffer(10, 5);
        var parser = new AnsiParser(buffer);
        parser.Feed("top\r\n");
        parser.Feed("\u001b[2;4r");
        parser.Feed("\u001b[4;1H");
        parser.Feed("aa\r\nbb\r\ncc\r\ndd");
        Check("区域外首行保留", buffer.GetLineText(0) == "top", buffer.GetLineText(0));
        Check("滚动区域最后一行为 dd", buffer.GetLineText(3) == "dd", buffer.GetLineText(3));
        Check("区域滚动不回滚", buffer.ScrollbackCount == 0, buffer.ScrollbackCount.ToString());
    }

    private static void TestAlternateScreen()
    {
        Console.WriteLine("备用屏");
        var buffer = new TerminalBuffer(10, 4);
        var parser = new AnsiParser(buffer);
        parser.Feed("primary");
        parser.Feed("\u001b[?1049h");
        Check("进入备用屏", buffer.IsAlternate);
        parser.Feed("ALT");
        Check("备用屏内容", buffer.GetLineText(0).Trim() == "ALT", buffer.GetLineText(0));
        parser.Feed("\u001b[?1049l");
        Check("退出备用屏", !buffer.IsAlternate);
        Check("主屏内容恢复", buffer.GetLineText(0) == "primary", buffer.GetLineText(0));
    }

    private static void TestAutowrap()
    {
        Console.WriteLine("自动换行");
        var buffer = new TerminalBuffer(5, 3);
        var parser = new AnsiParser(buffer);
        parser.Feed("abcde");
        Check("第 5 列后进入待换行", buffer.WrapPending && buffer.CursorY == 0,
            $"{buffer.WrapPending},{buffer.CursorY}");
        parser.Feed("f");
        Check("下一行继续", buffer.GetLineText(1) == "f", buffer.GetLineText(1));
    }

    private static void TestSearch()
    {
        Console.WriteLine("搜索");
        var buffer = new TerminalBuffer(30, 4);
        var parser = new AnsiParser(buffer);
        parser.Feed("Alpha beta\r\nGamma ALPHA\r\ndone");
        var matches = buffer.FindAll("alpha");
        Check("忽略大小写找到两处", matches.Count == 2, matches.Count.ToString());
        Check("行号正确", matches[0].Line == 0 && matches[1].Line == 1,
            $"{matches[0].Line},{matches[1].Line}");
        var caseSensitive = buffer.FindAll("ALPHA", true);
        Check("区分大小写找到一处", caseSensitive.Count == 1, caseSensitive.Count.ToString());
    }

    private static void TestTabAndBackspace()
    {
        Console.WriteLine("制表符与退格");
        var buffer = new TerminalBuffer(40, 3);
        var parser = new AnsiParser(buffer);
        parser.Feed("a\tb\bc");
        Check("Tab 到第 8 列", buffer.GetLine(0).Cells[8].Text == "c", buffer.GetLine(0).Cells[8].Text);
        Check("退格后光标位置", buffer.CursorX == 9, buffer.CursorX.ToString());
    }

    private static void TestSessionQueries()
    {
        Console.WriteLine("终端查询响应");
        var buffer = new TerminalBuffer(20, 5);
        var parser = new AnsiParser(buffer);
        string? response = null;
        buffer.ResponseRequested += value => response = value;
        parser.Feed("\u001b[3;7H\u001b[6n");
        Check("DSR 返回光标位置", response == "\u001b[3;7R", response);
    }

    private static void TestStartupOptions()
    {
        Console.WriteLine("启动参数");
        var directory = Path.GetFullPath(Path.GetTempPath());
        Check(
            "--directory 独立参数",
            StartupOptions.ParseDirectory(new[] { "--directory", directory }) == directory);
        Check(
            "--directory= 合并参数",
            StartupOptions.ParseDirectory(new[] { "--directory=" + directory }) == directory);
        Check(
            "缺少目录参数",
            StartupOptions.ParseDirectory(new[] { "--directory" }) == null);
        Check(
            "不存在的目录",
            StartupOptions.ParseDirectory(new[] { "--directory", Path.Combine(directory, "CmdDock-No-Such-Dir") }) == null);
        var driveRoot = Path.GetPathRoot(directory)!;
        Check("右键菜单支持磁盘根目录", StartupOptions.ParseDirectory(new[] { "--directory", driveRoot + @"\." }) == driveRoot);
    }

    private static void TestConPtyOneShot()
    {
        Console.WriteLine("ConPTY 一次性命令");
        var connection = new ConPtyConnection();
        var output = new System.Text.StringBuilder();
        connection.DataReceived += text =>
        {
            lock (output)
            {
                output.Append(text);
            }
        };

        try
        {
            connection.Start("cmd.exe /d /c \"echo CmdDock-PTY-OK\"", Environment.CurrentDirectory, 100, 30);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 8000)
            {
                lock (output)
                {
                    if (output.ToString().Contains("CmdDock-PTY-OK", StringComparison.Ordinal))
                    {
                        break;
                    }
                }

                Thread.Sleep(50);
            }

            string text;
            lock (output)
            {
                text = output.ToString();
            }

            Check("读取到子进程输出", text.Contains("CmdDock-PTY-OK", StringComparison.Ordinal), text.Length.ToString());
            connection.Resize(120, 40);
            Check("Resize 后尺寸更新", connection.Columns == 120 && connection.Rows == 40);
        }
        catch (Exception ex)
        {
            Check("ConPTY 启动", false, ex.Message);
        }
        finally
        {
            connection.Dispose();
        }
    }

    private static void TestConPtyInteractive()
    {
        Console.WriteLine("ConPTY 交互会话");
        var profile = new ShellProfile
        {
            Id = "cmd",
            Name = "cmd",
            CommandLine = "cmd.exe /d",
            WorkingDirectory = "%USERPROFILE%",
        };
        var session = new TerminalSession(profile, 90, 28, 2000);
        try
        {
            session.Start();
            Pump(900);
            session.Write("echo CmdDock-Interactive-OK\r");
            var found = false;
            for (var i = 0; i < 60 && !found; i++)
            {
                Pump(100);
                found = session.Buffer.GetAllText().Contains("CmdDock-Interactive-OK", StringComparison.Ordinal);
            }

            Check("交互命令输出", found);
            Check("解析后光标在屏幕内", session.Buffer.CursorX >= 0 && session.Buffer.CursorY >= 0);
            TestHistory(session);
            session.Write("exit\r");
            for (var i = 0; i < 50 && !session.HasExited; i++)
            {
                Pump(100);
            }

            Check("exit 后进程退出", session.HasExited, session.HasExited.ToString());
        }
        catch (Exception ex)
        {
            Check("交互会话", false, ex.Message);
        }
        finally
        {
            session.Dispose();
            Pump(300);
        }
    }

    private static void TestHistory(TerminalSession session)
    {
        session.RememberCommand("echo one");
        session.RememberCommand("echo one");
        session.RememberCommand("echo two");
        Check("历史去重", session.History.Count == 2, session.History.Count.ToString());
    }

    private static void Pump(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(Math.Max(10, milliseconds)),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
