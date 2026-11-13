using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CmdDock.Interop;

/// <summary>
/// 基于 Windows ConPTY 的伪控制台连接：启动子进程并通过管道收发 UTF-8 文本。
/// </summary>
public sealed class ConPtyConnection : IDisposable
{
    private readonly object _writeLock = new();
    private IntPtr _hpc;
    private IntPtr _processHandle;
    private IntPtr _ptyInputRead;
    private IntPtr _ptyOutputWrite;
    private FileStream? _input;
    private FileStream? _output;
    private Thread? _readThread;
    private Thread? _waitThread;
    private volatile bool _disposed;
    private volatile bool _exited;

    public event Action<string>? DataReceived;
    public event Action<int>? ProcessExited;

    public int ProcessId { get; private set; }
    public short Columns { get; private set; }
    public short Rows { get; private set; }
    public string CommandLine { get; private set; } = string.Empty;

    public bool Start(string commandLine, string? workingDirectory, short columns, short rows)
    {
        if (_disposed)
        {
            throw new ObjectDisposedException(nameof(ConPtyConnection));
        }

        Columns = Math.Max((short)2, columns);
        Rows = Math.Max((short)2, rows);
        CommandLine = commandLine;

        IntPtr inputRead = IntPtr.Zero;
        IntPtr inputWrite = IntPtr.Zero;
        IntPtr outputRead = IntPtr.Zero;
        IntPtr outputWrite = IntPtr.Zero;
        IntPtr attributeList = IntPtr.Zero;
        var attributeListSize = IntPtr.Zero;

        try
        {
            if (!NativeMethods.CreatePipe(out inputRead, out inputWrite, IntPtr.Zero, 0))
            {
                throw new IOException("创建 ConPTY 输入管道失败，错误码 " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }

            if (!NativeMethods.CreatePipe(out outputRead, out outputWrite, IntPtr.Zero, 0))
            {
                throw new IOException("创建 ConPTY 输出管道失败，错误码 " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }

            var size = new NativeMethods.COORD(Columns, Rows);
            var hr = NativeMethods.CreatePseudoConsole(size, inputRead, outputWrite, 0, out _hpc);
            if (hr != 0)
            {
                throw new IOException($"CreatePseudoConsole 失败：0x{hr:X8}");
            }

            // 伪控制台在生命周期内需要使用这两个句柄，保持打开到 Dispose。
            _ptyInputRead = inputRead;
            inputRead = IntPtr.Zero;
            _ptyOutputWrite = outputWrite;
            outputWrite = IntPtr.Zero;

            NativeMethods.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attributeListSize);
            attributeList = System.Runtime.InteropServices.Marshal.AllocHGlobal(attributeListSize);
            if (!NativeMethods.InitializeProcThreadAttributeList(attributeList, 1, 0, ref attributeListSize))
            {
                throw new IOException("初始化进程属性列表失败，错误码 " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }

            if (!NativeMethods.UpdateProcThreadAttribute(
                    attributeList,
                    0,
                    (IntPtr)NativeMethods.ProcThreadAttributePseudoConsole,
                    _hpc,
                    (IntPtr)IntPtr.Size,
                    IntPtr.Zero,
                    IntPtr.Zero))
            {
                throw new IOException("绑定 ConPTY 到进程失败，错误码 " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }

            var startupInfo = new NativeMethods.STARTUPINFOEX();
            startupInfo.StartupInfo.cb = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.STARTUPINFOEX>();
            startupInfo.StartupInfo.dwFlags = NativeMethods.StartfUseStdHandles;
            startupInfo.StartupInfo.hStdInput = IntPtr.Zero;
            startupInfo.StartupInfo.hStdOutput = IntPtr.Zero;
            startupInfo.StartupInfo.hStdError = IntPtr.Zero;
            startupInfo.lpAttributeList = attributeList;

            var flags = NativeMethods.ExtendedStartupInfoPresent | NativeMethods.CreateUnicodeEnvironment;
            if (!NativeMethods.CreateProcess(
                    null,
                    commandLine,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    false,
                    flags,
                    IntPtr.Zero,
                    string.IsNullOrWhiteSpace(workingDirectory) ? null : workingDirectory,
                    ref startupInfo,
                    out var processInfo))
            {
                throw new IOException("启动终端进程失败，错误码 " + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }

            _processHandle = processInfo.hProcess;
            ProcessId = processInfo.dwProcessId;
            if (processInfo.hThread != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(processInfo.hThread);
            }

            _input = new FileStream(new SafeFileHandle(inputWrite, true), FileAccess.Write, 4096, false);
            inputWrite = IntPtr.Zero;
            _output = new FileStream(new SafeFileHandle(outputRead, true), FileAccess.Read, 8192, false);
            outputRead = IntPtr.Zero;

            _readThread = new Thread(ReadLoop)
            {
                IsBackground = true,
                Name = "CmdDock.PtyReader",
            };
            _readThread.Start();

            _waitThread = new Thread(WaitLoop)
            {
                IsBackground = true,
                Name = "CmdDock.PtyWaiter",
            };
            _waitThread.Start();

            return true;
        }
        catch
        {
            if (_hpc != IntPtr.Zero)
            {
                NativeMethods.ClosePseudoConsole(_hpc);
                _hpc = IntPtr.Zero;
            }

            if (inputRead != IntPtr.Zero) NativeMethods.CloseHandle(inputRead);
            if (inputWrite != IntPtr.Zero) NativeMethods.CloseHandle(inputWrite);
            if (outputRead != IntPtr.Zero) NativeMethods.CloseHandle(outputRead);
            if (outputWrite != IntPtr.Zero) NativeMethods.CloseHandle(outputWrite);
            if (_processHandle != IntPtr.Zero)
            {
                NativeMethods.CloseHandle(_processHandle);
                _processHandle = IntPtr.Zero;
            }

            throw;
        }
        finally
        {
            if (attributeList != IntPtr.Zero)
            {
                NativeMethods.DeleteProcThreadAttributeList(attributeList);
                System.Runtime.InteropServices.Marshal.FreeHGlobal(attributeList);
            }
        }
    }

    public void Write(string text)
    {
        if (_disposed || string.IsNullOrEmpty(text))
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(text);
        lock (_writeLock)
        {
            try
            {
                _input?.Write(bytes, 0, bytes.Length);
                _input?.Flush();
            }
            catch (Exception)
            {
                // 进程已退出时管道会被关闭，忽略后续输入。
            }
        }
    }

    public void WriteRaw(byte[] bytes)
    {
        if (_disposed || bytes.Length == 0)
        {
            return;
        }

        lock (_writeLock)
        {
            try
            {
                _input?.Write(bytes, 0, bytes.Length);
                _input?.Flush();
            }
            catch (Exception)
            {
            }
        }
    }

    public void Resize(short columns, short rows)
    {
        if (_disposed || _hpc == IntPtr.Zero)
        {
            return;
        }

        columns = Math.Max((short)2, columns);
        rows = Math.Max((short)2, rows);
        if (columns == Columns && rows == Rows)
        {
            return;
        }

        Columns = columns;
        Rows = rows;
        try
        {
            NativeMethods.ResizePseudoConsole(_hpc, new NativeMethods.COORD(columns, rows));
        }
        catch (Exception)
        {
        }
    }

    private void ReadLoop()
    {
        var decoder = new UTF8Encoding(false, false).GetDecoder();
        var buffer = new byte[16384];
        var chars = new char[16384];

        try
        {
            while (!_disposed)
            {
                var count = _output!.Read(buffer, 0, buffer.Length);
                if (count <= 0)
                {
                    break;
                }

                var charCount = decoder.GetChars(buffer, 0, count, chars, 0, false);
                if (charCount > 0)
                {
                    DataReceived?.Invoke(new string(chars, 0, charCount));
                }
            }
        }
        catch (Exception)
        {
            // 关闭时管道会中断读取。
        }
    }

    private void WaitLoop()
    {
        if (_processHandle == IntPtr.Zero)
        {
            return;
        }

        NativeMethods.WaitForSingleObject(_processHandle, 0xFFFFFFFF);
        _exited = true;
        uint exitCode = 0;
        NativeMethods.GetExitCodeProcess(_processHandle, out exitCode);
        try
        {
            ProcessExited?.Invoke(unchecked((int)exitCode));
        }
        catch (Exception)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            _input?.Dispose();
        }
        catch (Exception)
        {
        }

        _input = null;

        if (!_exited && _processHandle != IntPtr.Zero)
        {
            NativeMethods.WaitForSingleObject(_processHandle, 400);
            if (!_exited)
            {
                NativeMethods.TerminateProcess(_processHandle, 1);
            }
        }

        if (_hpc != IntPtr.Zero)
        {
            try
            {
                NativeMethods.ClosePseudoConsole(_hpc);
            }
            catch (Exception)
            {
            }

            _hpc = IntPtr.Zero;
        }

        if (_ptyInputRead != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(_ptyInputRead);
            _ptyInputRead = IntPtr.Zero;
        }

        if (_ptyOutputWrite != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(_ptyOutputWrite);
            _ptyOutputWrite = IntPtr.Zero;
        }

        try
        {
            _output?.Dispose();
        }
        catch (Exception)
        {
        }

        _output = null;

        if (_processHandle != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(_processHandle);
            _processHandle = IntPtr.Zero;
        }
    }
}
