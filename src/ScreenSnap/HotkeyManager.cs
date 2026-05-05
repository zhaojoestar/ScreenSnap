using System.Runtime.InteropServices;

namespace ScreenSnap;

public class HotkeyManager : IDisposable
{
    private const int HOTKEY_ID = 1;
    private readonly Action _onHotkey;
    private readonly CancellationTokenSource _cts = new();
    private IntPtr _hwnd;
    private Thread? _messageThread;
    private WndProcDelegate? _wndProcDelegate; // Kept alive to prevent GC

    public bool Registered { get; private set; }

    // Delegate matching the Win32 WNDPROC signature
    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public HotkeyManager(Action onHotkey)
    {
        _onHotkey = onHotkey;
    }

    public bool Register()
    {
        _messageThread = new Thread(MessagePump)
        {
            Name = "HotkeyMessagePump",
            IsBackground = true
        };
        _messageThread.SetApartmentState(ApartmentState.STA);
        _messageThread.Start();

        // Wait for the window to be created
        for (int i = 0; i < 50 && _hwnd == IntPtr.Zero; i++)
            Thread.Sleep(10);

        if (_hwnd == IntPtr.Zero)
            return false;

        Registered = NativeMethods.RegisterHotKey(_hwnd, HOTKEY_ID, NativeMethods.MOD_NONE, NativeMethods.VK_F12);
        return Registered;
    }

    private void MessagePump()
    {
        // Create a delegate for the window procedure and keep it alive
        _wndProcDelegate = WndProcImpl;
        var wndProcPtr = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate);

        // Register a simple window class
        var className = $"ScreenSnap_Hotkey_{Guid.NewGuid():N}";
        var wcex = new NativeMethods.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = wndProcPtr,
            hInstance = NativeMethods.GetModuleHandle(null),
            lpszClassName = className
        };

        NativeMethods.RegisterClassEx(ref wcex);

        _hwnd = NativeMethods.CreateWindowEx(
            0, className, "ScreenSnapHotkey", 0,
            0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandle(null), IntPtr.Zero);

        // Win32 message loop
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

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }
    }

    private IntPtr WndProcImpl(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeMethods.WM_HOTKEY && (int)wParam == HOTKEY_ID)
        {
            _onHotkey();
            return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (Registered)
        {
            NativeMethods.UnregisterHotKey(_hwnd, HOTKEY_ID);
            Registered = false;
        }
        _cts.Cancel();
        _cts.Dispose();
    }
}
