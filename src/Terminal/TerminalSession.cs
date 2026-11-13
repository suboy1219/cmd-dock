using System.Collections.Concurrent;
using System.Windows.Threading;
using CmdDock.Interop;
using CmdDock.Models;

namespace CmdDock.Terminal;

public sealed class TerminalSession : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly ConcurrentQueue<string> _pending = new();
    private ConPtyConnection _pty = new();
    private int _pumpScheduled;
    private bool _started;
    private bool _disposed;
    private string _lastTitle = string.Empty;

    public TerminalSession(ShellProfile profile, int columns, int rows, int scrollback)
    {
        Profile = profile;
        _dispatcher = Dispatcher.CurrentDispatcher;
        Buffer = new TerminalBuffer(columns, rows, scrollback);
        Parser = new AnsiParser(Buffer);
        Buffer.TitleChanged += title =>
        {
            _lastTitle = title;
            TitleChanged?.Invoke(title);
        };
        Buffer.Bell += () => Bell?.Invoke();
        Buffer.ResponseRequested += sequence => _pty.Write(sequence);
        Wire(_pty);
    }

    public ShellProfile Profile { get; }
    public TerminalBuffer Buffer { get; }
    public AnsiParser Parser { get; }
    public List<string> History { get; } = new();
    public bool HasExited { get; private set; }
    public int ExitCode { get; private set; }
    public int ProcessId => _pty.ProcessId;
    public string LastTitle => _lastTitle;
    public bool IsRunning => _started && !HasExited && !_disposed;

    public event Action? Updated;
    public event Action<string>? TitleChanged;
    public event Action<int>? Exited;
    public event Action? Bell;

    private void Wire(ConPtyConnection connection)
    {
        connection.DataReceived += Enqueue;
        connection.ProcessExited += code => _dispatcher.BeginInvoke(new Action(() =>
        {
            HasExited = true;
            ExitCode = code;
            Exited?.Invoke(code);
        }));
    }

    public bool Start()
    {
        if (_started)
        {
            return !HasExited;
        }

        try
        {
            _started = _pty.Start(Profile.GetCommandLine(), Profile.ExpandedWorkingDirectory, (short)Buffer.Columns, (short)Buffer.Rows);
            return true;
        }
        catch (Exception ex)
        {
            FeedLocal($"[CmdDock] 启动 {Profile.Name} 失败：{ex.Message}\r\n");
            HasExited = true;
            return false;
        }
    }

    public void FeedLocal(string text)
    {
        _parserFeedQueue.Enqueue(text);
        SchedulePump();
    }

    private readonly ConcurrentQueue<string> _parserFeedQueue = new();

    private void Enqueue(string text)
    {
        _parserFeedQueue.Enqueue(text);
        SchedulePump();
    }

    private void SchedulePump()
    {
        if (Interlocked.Exchange(ref _pumpScheduled, 1) == 0)
        {
            try
            {
                _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Pump));
            }
            catch (Exception)
            {
                Interlocked.Exchange(ref _pumpScheduled, 0);
            }
        }
    }

    private void Pump()
    {
        try
        {
            while (_parserFeedQueue.TryDequeue(out var chunk))
            {
                Parser.Feed(chunk);
            }
        }
        catch (Exception ex)
        {
            Parser.Feed($"\r\n[CmdDock] 解析输出出错：{ex.Message}\r\n");
        }
        finally
        {
            Interlocked.Exchange(ref _pumpScheduled, 0);
            if (!_parserFeedQueue.IsEmpty)
            {
                SchedulePump();
            }
        }

        Updated?.Invoke();
    }

    public void Write(string text)
    {
        if (_disposed)
        {
            return;
        }

        if (HasExited)
        {
            return;
        }

        _pty.Write(text);
    }

    public void WriteRaw(byte[] bytes)
    {
        if (!_disposed && !HasExited)
        {
            _pty.WriteRaw(bytes);
        }
    }

    public void Resize(int columns, int rows)
    {
        if (_disposed)
        {
            return;
        }

        if (columns == Buffer.Columns && rows == Buffer.Rows)
        {
            return;
        }

        Buffer.Resize(columns, rows);
        _pty.Resize((short)columns, (short)rows);
        Updated?.Invoke();
    }

    public void RememberCommand(string command)
    {
        var trimmed = command.Trim();
        if (trimmed.Length == 0)
        {
            return;
        }

        if (History.Count == 0 || !string.Equals(History[^1], trimmed, StringComparison.Ordinal))
        {
            History.Add(trimmed);
            if (History.Count > 500)
            {
                History.RemoveAt(0);
            }
        }
    }

    public bool Restart()
    {
        if (_disposed)
        {
            return false;
        }

        var old = _pty;
        old.DataReceived -= Enqueue;
        Task.Run(() =>
        {
            try
            {
                old.Dispose();
            }
            catch (Exception)
            {
            }
        });

        while (_parserFeedQueue.TryDequeue(out _))
        {
        }

        Buffer.Reset();
        Parser.Reset();
        HasExited = false;
        ExitCode = 0;
        _started = false;
        _pty = new ConPtyConnection();
        Wire(_pty);
        return Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var pty = _pty;
        Task.Run(() =>
        {
            try
            {
                pty.Dispose();
            }
            catch (Exception)
            {
            }
        });
    }
}
