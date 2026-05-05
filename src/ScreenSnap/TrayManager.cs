using System.Drawing;
using System.Runtime.InteropServices;

namespace ScreenSnap;

public class TrayManager : IDisposable
{
    private const int TRAY_ID = 1;

    public const int CMD_OPEN_FOLDER = 1001;
    public const int CMD_RECENT_BASE = 2000;
    public const int CMD_AUTOSTART = 3001;
    public const int CMD_EXIT = 4001;

    private IntPtr _hwnd;
    private readonly Action _onOpenFolder;
    private readonly Action<string> _onOpenFile;
    private readonly Action _onToggleAutoStart;
    private readonly Func<bool> _isAutoStartEnabled;
    private readonly Action _onExit;
    private readonly List<string> _recentFiles = [];
    private Icon? _icon;
    private Thread? _messageThread;
    private readonly CancellationTokenSource _cts = new();

    // Store WndProc delegate to prevent GC collection
    private readonly NativeMethods.WndProcDelegate _wndProcDelegate;

    public IntPtr Handle => _hwnd;

    public TrayManager(
        Action onOpenFolder,
        Action<string> onOpenFile,
        Action onToggleAutoStart,
        Func<bool> isAutoStartEnabled,
        Action onExit)
    {
        _onOpenFolder = onOpenFolder;
        _onOpenFile = onOpenFile;
        _onToggleAutoStart = onToggleAutoStart;
        _isAutoStartEnabled = isAutoStartEnabled;
        _onExit = onExit;
        _wndProcDelegate = WndProc;
    }

    public void Initialize()
    {
        _messageThread = new Thread(MessagePump)
        {
            Name = "TrayMessagePump",
            IsBackground = true
        };
        _messageThread.SetApartmentState(ApartmentState.STA);
        _messageThread.Start();

        for (int i = 0; i < 50 && _hwnd == IntPtr.Zero; i++)
            Thread.Sleep(10);

        _icon = CreateTrayIcon();
        AddTrayIcon();
    }

    public void AddRecentFile(string path)
    {
        _recentFiles.Insert(0, path);
        if (_recentFiles.Count > 5)
            _recentFiles.RemoveAt(_recentFiles.Count - 1);
    }

    public void ShowBalloon(string title, string message, int iconType = NativeMethods.NIIF_INFO)
    {
        var nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = TRAY_ID,
            uFlags = NativeMethods.NIF_INFO,
            szInfoTitle = title,
            szInfo = message,
            dwInfoFlags = iconType,
            uTimeoutOrVersion = 3000
        };
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref nid);
    }

    private void AddTrayIcon()
    {
        var nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = TRAY_ID,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = NativeMethods.WM_TRAYICON,
            hIcon = _icon!.Handle,
            szTip = "ScreenSnap"
        };
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref nid);
        nid.uTimeoutOrVersion = 4;
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_SETVERSION, ref nid);
    }

    private void ShowContextMenu()
    {
        var menu = NativeMethods.CreatePopupMenu();

        NativeMethods.AppendMenu(menu, NativeMethods.MF_DEFAULT, CMD_OPEN_FOLDER, "Open Screenshot Folder");

        if (_recentFiles.Count > 0)
        {
            var recentMenu = NativeMethods.CreatePopupMenu();
            for (int i = 0; i < _recentFiles.Count; i++)
            {
                var fileName = Path.GetFileName(_recentFiles[i]);
                NativeMethods.AppendMenu(recentMenu, NativeMethods.MF_STRING, CMD_RECENT_BASE + i, fileName);
            }
            NativeMethods.AppendMenu(menu, NativeMethods.MF_POPUP, (int)recentMenu, "Recent Screenshots");
        }

        NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, 0, "");

        var autoStartChecked = _isAutoStartEnabled() ? NativeMethods.MF_CHECKED : NativeMethods.MF_UNCHECKED;
        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING | autoStartChecked, CMD_AUTOSTART, "Auto-start");

        NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, 0, "");

        NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, CMD_EXIT, "Exit");

        NativeMethods.SetForegroundWindow(_hwnd);
        NativeMethods.GetCursorPos(out var pt);
        NativeMethods.TrackPopupMenu(menu, NativeMethods.TPM_BOTTOMALIGN | NativeMethods.TPM_LEFTBUTTON, pt.X, pt.Y, 0, _hwnd, IntPtr.Zero);
        NativeMethods.DestroyMenu(menu);
    }

    private void OnCommand(int cmdId)
    {
        switch (cmdId)
        {
            case CMD_OPEN_FOLDER:
                _onOpenFolder();
                break;
            case CMD_AUTOSTART:
                _onToggleAutoStart();
                break;
            case CMD_EXIT:
                _onExit();
                break;
            default:
                if (cmdId >= CMD_RECENT_BASE && cmdId < CMD_RECENT_BASE + _recentFiles.Count)
                    _onOpenFile(_recentFiles[cmdId - CMD_RECENT_BASE]);
                break;
        }
    }

    private void MessagePump()
    {
        var className = $"ScreenSnap_Tray_{Guid.NewGuid():N}";
        var wcex = new NativeMethods.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance = NativeMethods.GetModuleHandle(null),
            lpszClassName = className
        };

        NativeMethods.RegisterClassEx(ref wcex);

        _hwnd = NativeMethods.CreateWindowEx(
            0, className, "ScreenSnapTray", 0,
            0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandle(null), IntPtr.Zero);

        while (!_cts.IsCancellationRequested)
        {
            if (NativeMethods.PeekMessage(out var msg, IntPtr.Zero, 0, 0, 1))
            {
                NativeMethods.TranslateMessage(ref msg);
                NativeMethods.DispatchMessage(ref msg);
            }
            else
            {
                Thread.Sleep(10);
            }
        }

        // Remove tray icon
        var nid = new NativeMethods.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = TRAY_ID
        };
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref nid);

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_TRAYICON)
        {
            // NOTIFYICONDATA_VERSION_4 packs: LOWORD(lParam)=uID, HIWORD(lParam)=mouseMsg
            var mouseMsg = (int)(lParam.ToInt64() >> 16) & 0xFFFF;
            if (mouseMsg == 0x0203) // WM_LBUTTONDBLCLK
            {
                _onOpenFolder();
                return IntPtr.Zero;
            }
            if (mouseMsg == 0x0205) // WM_RBUTTONUP
            {
                ShowContextMenu();
                return IntPtr.Zero;
            }
        }

        if (msg == NativeMethods.WM_COMMAND)
        {
            OnCommand((int)wParam);
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private static Icon CreateTrayIcon()
    {
        var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);

        using var pen = new Pen(Color.White, 1);
        using var brush = new SolidBrush(Color.FromArgb(200, 200, 200));
        g.FillRectangle(brush, 2, 4, 12, 9);
        g.DrawRectangle(pen, 2, 4, 12, 9);

        g.FillEllipse(Brushes.Black, 4, 6, 7, 5);
        g.FillEllipse(Brushes.DarkBlue, 6, 7, 3, 3);

        return Icon.FromHandle(bmp.GetHicon());
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        _icon?.Dispose();
    }
}
