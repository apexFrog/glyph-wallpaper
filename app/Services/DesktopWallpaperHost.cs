using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GlyphWallpaper.Services;

/// <summary>
/// Hardened Windows desktop wallpaper host:
/// - Win10 & Win11 21H2-23H2 sibling WorkerW + Win11 24H2+ Progman-child WorkerW support
/// - Multi-monitor VirtualScreen coordinate offset + PerMonitorV2 DPI
/// - Safe RestoreDesktopWallpaper (never hides SHELLDLL_DefView or active children)
/// - 0% CPU kernel-wait watchdog process so Task Manager kill / crash never leaves a black desktop
/// - Fullscreen app detection for auto-pause + Explorer restart detection
/// </summary>
public static class DesktopWallpaperHost
{
    private const uint SMTO_NORMAL = 0x0000;
    private const uint WM_SPAWN_WORKER = 0x052C;

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const long WS_CHILD = 0x40000000L;
    private const long WS_POPUP = 0x80000000L;
    private const long WS_VISIBLE = 0x10000000L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;

    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private const uint SPI_GETDESKWALLPAPER = 0x0073;
    private const uint SPI_SETDESKWALLPAPER = 0x0014;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint SPIF_SENDCHANGE = 0x02;
    private const uint RDW_INVALIDATE = 0x0001;
    private const uint RDW_ERASE = 0x0004;
    private const uint RDW_ALLCHILDREN = 0x0080;
    private const uint RDW_UPDATENOW = 0x0100;
    private const int SW_HIDE = 0;
    private const int SW_SHOWNOACTIVATE = 4;

    private static readonly IntPtr HWND_BOTTOM = new(1);

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam,
        uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, string? pvParam, uint fWinIni);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private static IntPtr _attachedWorkerW = IntPtr.Zero;
    private static Process? _watchdogProc;
    private static EventWaitHandle? _cleanExitEvent;

    public static string CleanExitEventName(int pid) => $"GlyphWallpaper_CleanExit_{pid}";

    /// <summary>
    /// Finds or spawns the desktop WorkerW layer behind desktop icons.
    /// Supports both Windows 10/11 (21H2-23H2) sibling WorkerW and Windows 11 24H2+ Progman-child WorkerW.
    /// </summary>
    public static IntPtr GetWorkerW()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return IntPtr.Zero;

        // Ask Progman to spawn the WorkerW wallpaper host layer (both signatures for max Win10/11 compat)
        SendMessageTimeout(progman, WM_SPAWN_WORKER, new IntPtr(0x0D), new IntPtr(0x01), SMTO_NORMAL, 1000, out _);
        SendMessageTimeout(progman, WM_SPAWN_WORKER, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out _);

        IntPtr workerW = IntPtr.Zero;

        // Classic Win10 / Win11 21H2-23H2: find top-level window owning SHELLDLL_DefView, then its sibling WorkerW
        EnumWindows((topHandle, _) =>
        {
            IntPtr defView = FindWindowEx(topHandle, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                workerW = FindWindowEx(IntPtr.Zero, topHandle, "WorkerW", null);
                return false;
            }
            return true;
        }, IntPtr.Zero);

        // Windows 11 24H2+: WorkerW can be a direct child of Progman behind SHELLDLL_DefView
        if (workerW == IntPtr.Zero)
        {
            IntPtr childWorker = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            if (childWorker != IntPtr.Zero &&
                FindWindowEx(childWorker, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero)
            {
                workerW = childWorker;
            }
        }

        return workerW != IntPtr.Zero ? workerW : progman;
    }

    public static bool AttachToDesktop(Form form, Screen targetScreen)
    {
        IntPtr workerW = GetWorkerW();
        if (workerW == IntPtr.Zero) return false;

        IntPtr hwnd = form.Handle;

        long style = GetWindowLongPtr64(hwnd, GWL_STYLE).ToInt64();
        style &= ~WS_POPUP;
        style |= WS_CHILD | WS_VISIBLE;
        SetWindowLongPtr64(hwnd, GWL_STYLE, new IntPtr(style));

        long exStyle = GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64();
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));

        SetParent(hwnd, workerW);
        ShowWindow(workerW, SW_SHOWNOACTIVATE);
        _attachedWorkerW = workerW;

        // WorkerW coordinate space starts at VirtualScreen.Location (supports negative left monitors)
        var virtualBounds = SystemInformation.VirtualScreen;
        int relX = targetScreen.Bounds.X - virtualBounds.X;
        int relY = targetScreen.Bounds.Y - virtualBounds.Y;

        SetWindowPos(
            hwnd,
            HWND_BOTTOM,
            relX,
            relY,
            targetScreen.Bounds.Width,
            targetScreen.Bounds.Height,
            SWP_NOACTIVATE | SWP_SHOWWINDOW | SWP_FRAMECHANGED);

        return true;
    }

    /// <summary>
    /// Verifies the form is still parented to a live WorkerW (recovers automatically if Explorer restarted).
    /// </summary>
    public static bool IsStillAttached(Form form)
    {
        if (form.IsDisposed || !form.IsHandleCreated) return false;
        IntPtr parent = GetParent(form.Handle);
        if (parent == IntPtr.Zero || !IsWindow(parent)) return false;
        if (_attachedWorkerW != IntPtr.Zero && !IsWindow(_attachedWorkerW)) return false;
        return true;
    }

    public static void DetachFromDesktop(Form form)
    {
        if (form.IsDisposed || !form.IsHandleCreated) return;
        IntPtr hwnd = form.Handle;
        SetParent(hwnd, IntPtr.Zero);
        _attachedWorkerW = IntPtr.Zero;

        long style = GetWindowLongPtr64(hwnd, GWL_STYLE).ToInt64();
        style &= ~WS_CHILD;
        SetWindowLongPtr64(hwnd, GWL_STYLE, new IntPtr(style));

        long exStyle = GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64();
        exStyle &= ~(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
        SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
    }

    private static (IntPtr DefViewHost, IntPtr WallpaperWorkerW) FindExistingDesktopLayers()
    {
        IntPtr defViewHost = IntPtr.Zero;
        IntPtr workerW = IntPtr.Zero;

        EnumWindows((topHandle, _) =>
        {
            IntPtr defView = FindWindowEx(topHandle, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero)
            {
                defViewHost = topHandle;
                workerW = FindWindowEx(IntPtr.Zero, topHandle, "WorkerW", null);
                return false;
            }
            return true;
        }, IntPtr.Zero);

        if (workerW == IntPtr.Zero)
        {
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr childWorker = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
                if (childWorker != IntPtr.Zero &&
                    FindWindowEx(childWorker, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero)
                {
                    workerW = childWorker;
                }
            }
        }

        return (defViewHost, workerW);
    }

    /// <summary>
    /// Hides the orphaned blank WorkerW layer and forces Windows Explorer to redraw the native
    /// desktop wallpaper so the desktop never stays black after detaching, exiting, or abrupt kill.
    /// </summary>
    public static void RestoreDesktopWallpaper(Form? attachedForm = null)
    {
        try
        {
            if (attachedForm != null && !attachedForm.IsDisposed && attachedForm.IsHandleCreated)
            {
                SetParent(attachedForm.Handle, IntPtr.Zero);
                attachedForm.Hide();
            }

            var (defViewHost, workerW) = FindExistingDesktopLayers();

            // Safety check: ONLY hide WorkerW if it does NOT own SHELLDLL_DefView and has no remaining children
            if (workerW != IntPtr.Zero &&
                FindWindowEx(workerW, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero &&
                FindWindowEx(workerW, IntPtr.Zero, null, null) == IntPtr.Zero)
            {
                ShowWindow(workerW, SW_HIDE);
            }

            var sb = new StringBuilder(512);
            string? wallpaperPath = null;
            if (SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
            {
                var p = sb.ToString().TrimEnd('\0');
                if (!string.IsNullOrWhiteSpace(p) && File.Exists(p))
                    wallpaperPath = p;
            }

            SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, wallpaperPath, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);

            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                InvalidateRect(progman, IntPtr.Zero, true);
                RedrawWindow(progman, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW);
            }
            if (defViewHost != IntPtr.Zero && defViewHost != progman)
            {
                InvalidateRect(defViewHost, IntPtr.Zero, true);
                RedrawWindow(defViewHost, IntPtr.Zero, IntPtr.Zero, RDW_INVALIDATE | RDW_ERASE | RDW_ALLCHILDREN | RDW_UPDATENOW);
            }
        }
        catch { }
    }

    public static void StartDesktopWatchdog()
    {
        try
        {
            if (_watchdogProc is { HasExited: false }) return;
            var exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return;

            int pid = Environment.ProcessId;
            _cleanExitEvent ??= new EventWaitHandle(false, EventResetMode.ManualReset, CleanExitEventName(pid));
            _cleanExitEvent.Reset();

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"--watchdog {pid}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            _watchdogProc = Process.Start(psi);
        }
        catch { }
    }

    public static void StopDesktopWatchdog()
    {
        try
        {
            _cleanExitEvent?.Set();
            if (_watchdogProc is { HasExited: false })
            {
                try { _watchdogProc.Kill(); } catch { }
            }
            _watchdogProc?.Dispose();
            _watchdogProc = null;
        }
        catch { }
    }

    public static void RunWatchdogLoop(int parentPid)
    {
        EventWaitHandle? cleanEv = null;
        try
        {
            EventWaitHandle.TryOpenExisting(CleanExitEventName(parentPid), out cleanEv);
        }
        catch { }

        try
        {
            using var parent = Process.GetProcessById(parentPid);
            parent.WaitForExit();
        }
        catch { }

        bool cleanExit = false;
        try
        {
            if (cleanEv != null)
            {
                cleanExit = cleanEv.WaitOne(0);
                cleanEv.Dispose();
            }
            else if (EventWaitHandle.TryOpenExisting(CleanExitEventName(parentPid), out var ev2))
            {
                using (ev2)
                {
                    cleanExit = ev2.WaitOne(0);
                }
            }
        }
        catch { }

        if (!cleanExit)
        {
            Thread.Sleep(100);
            RestoreDesktopWallpaper();
            Thread.Sleep(280);
            RestoreDesktopWallpaper();
        }
    }

    public static Screen ResolveScreen(string? deviceName)
    {
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            var match = Screen.AllScreens.FirstOrDefault(s =>
                string.Equals(s.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }
        return Screen.PrimaryScreen ?? Screen.AllScreens[0];
    }

    public static bool IsFullscreenAppOnScreen(Screen targetScreen, IntPtr ignoreHwnd1, IntPtr ignoreHwnd2)
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == ignoreHwnd1 || fg == ignoreHwnd2) return false;
        if (!IsWindowVisible(fg)) return false;

        var cls = new StringBuilder(64);
        GetClassName(fg, cls, cls.Capacity);
        string className = cls.ToString();
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            return false;

        if (!GetWindowRect(fg, out var r)) return false;
        var b = targetScreen.Bounds;
        return r.Left <= b.Left + 2 && r.Top <= b.Top + 2 && r.Right >= b.Right - 2 && r.Bottom >= b.Bottom - 2;
    }
}
