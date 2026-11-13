using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace CmdDock.Services;

public sealed class TrayIconService : IDisposable
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Drawing.Icon _icon;

    public TrayIconService()
    {
        _icon = LoadIcon();
        var menu = new Forms.ContextMenuStrip();
        var showItem = new Forms.ToolStripMenuItem("显示 CmdDock");
        showItem.Click += (_, _) => ShowRequested?.Invoke();
        var exitItem = new Forms.ToolStripMenuItem("退出 CmdDock");
        exitItem.Click += (_, _) => ExitRequested?.Invoke();
        menu.Items.Add(showItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(exitItem);

        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _icon,
            Text = "CmdDock",
            ContextMenuStrip = menu,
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
    public event Action? ExitRequested;

    public void ShowIcon() => _notifyIcon.Visible = true;

    public void HideIcon() => _notifyIcon.Visible = false;

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _icon.Dispose();
    }

    private static Drawing.Icon LoadIcon()
    {
        try
        {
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
