using System.Diagnostics;
using System.IO;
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
