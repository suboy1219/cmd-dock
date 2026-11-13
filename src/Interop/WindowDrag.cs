using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CmdDock.Interop;

public static class WindowDrag
{
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int HtCaption = 0x0002;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public static void Begin(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        ReleaseCapture();
        SendMessage(handle, WmNcLeftButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
    }
}
