using System.Runtime.InteropServices;
using Avalonia.Controls;
using Gta6ModManager.Core.Infrastructure;

namespace Gta6ModManager.App.Services;

// Brings a window to the front and focuses it. On Linux the app runs as an X11 window (natively or
// through XWayland), and Window.Activate() sends an ordinary application request that window managers
// such as KWin refuse under focus-stealing prevention, because a tray click carries no recent input
// time. A request marked as coming from a pager/taskbar (source 2) is treated as the user's own
// action and honoured, which is what a tray click is.
public static class WindowFocus
{
    private static IntPtr _display;

    public static void BringToFront(Window window)
    {
        if (OperatingSystem.IsLinux() && TryActivateX11(window))
            return;

        window.Activate();
    }

    private static bool TryActivateX11(Window window)
    {
        try
        {
            var handle = window.TryGetPlatformHandle();
            if (handle is null || handle.HandleDescriptor != "XID" || handle.Handle == IntPtr.Zero)
                return false;

            if (_display == IntPtr.Zero)
                _display = XOpenDisplay(IntPtr.Zero);
            if (_display == IntPtr.Zero)
                return false;

            var message = new XClientMessageEvent
            {
                type = ClientMessage,
                send_event = 1,
                display = _display,
                window = handle.Handle,
                message_type = XInternAtom(_display, "_NET_ACTIVE_WINDOW", false),
                format = 32,
                l0 = (IntPtr)2,      // source indication: pager/taskbar
                l1 = IntPtr.Zero,    // timestamp: CurrentTime
                l2 = IntPtr.Zero
            };

            const long mask = SubstructureRedirectMask | SubstructureNotifyMask;
            if (XSendEvent(_display, XDefaultRootWindow(_display), false, (IntPtr)mask, ref message) == 0)
                return false;

            XFlush(_display);
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            Log.Warn($"Couldn't focus the window through X11: {ex.Message}");
            return false;
        }
    }

    private const int ClientMessage = 33;
    private const long SubstructureNotifyMask = 1L << 19;
    private const long SubstructureRedirectMask = 1L << 20;

    // XEvent is a union padded to 24 longs; XSendEvent reads all of it.
    [StructLayout(LayoutKind.Sequential, Size = 24 * 8)]
    private struct XClientMessageEvent
    {
        public int type;
        public IntPtr serial;
        public int send_event;
        public IntPtr display;
        public IntPtr window;
        public IntPtr message_type;
        public int format;
        public IntPtr l0, l1, l2, l3, l4;
    }

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(IntPtr name);

    [DllImport("libX11.so.6")]
    private static extern IntPtr XInternAtom(IntPtr display, [MarshalAs(UnmanagedType.LPStr)] string name, bool onlyIfExists);

    [DllImport("libX11.so.6")]
    private static extern IntPtr XDefaultRootWindow(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern int XSendEvent(IntPtr display, IntPtr window, bool propagate, IntPtr eventMask, ref XClientMessageEvent message);

    [DllImport("libX11.so.6")]
    private static extern int XFlush(IntPtr display);
}
