using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CmdDock.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Drawing.Icon _icon;
    private readonly Forms.ContextMenuStrip _menu;
    private bool _disposed;

    public TrayIconService()
    {
        _icon = LoadIcon();
        _menu = new Forms.ContextMenuStrip();
        var showItem = new Forms.ToolStripMenuItem("显示 CmdDock");
        showItem.Click += (_, _) => ShowRequested?.Invoke();
        var minimizeItem = new Forms.ToolStripMenuItem("最小化到托盘");
        minimizeItem.Click += (_, _) => MinimizeRequested?.Invoke();
        var exitItem = new Forms.ToolStripMenuItem("退出 CmdDock");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();
        _menu.Items.Add(showItem);
        _menu.Items.Add(minimizeItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "CmdDock",
            ContextMenuStrip = _menu,
            Visible = false,
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                ShowRequested?.Invoke();
            }
        };
        _notifyIcon.DoubleClick += (_, _) => ShowRequested?.Invoke();
    }

    public event Action? ShowRequested;
    public event Action? MinimizeRequested;
    public event Action? ExitRequested;

    public void ShowIcon() => _notifyIcon.Visible = true;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
    }

    private static Drawing.Icon LoadIcon()
    {
        try
        {
            using var stream = typeof(TrayIconService).Assembly.GetManifestResourceStream("CmdDock.app.ico");
            if (stream != null)
            {
                using var icon = new Drawing.Icon(stream);
                return (Drawing.Icon)icon.Clone();
            }

            if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
            {
                var icon = Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
                if (icon != null)
                {
                    return icon;
                }
            }
        }
        catch (Exception)
        {
        }

        return (Drawing.Icon)Drawing.SystemIcons.Application.Clone();
    }
}
