using System.Runtime.InteropServices;

namespace ScreenSnap;

public class HotkeyManager : IDisposable
{
    private const int HOTKEY_ID = 1;
    private readonly Action _onHotkey;
    private readonly CancellationTokenSource _cts = new();
    private readonly ManualResetEventSlim _readyEvent = new(false);
    private IntPtr _hwnd;
    private Thread? _messageThread;
    private WndProcDelegate? _wndProcDelegate;

    public bool Registered { get; private set; }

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

        // Wait for the message pump to create the window and register the hotkey
        _readyEvent.Wait(TimeSpan.FromSeconds(5));

        return Registered;
    }

    private void MessagePump()
    {
        _wndProcDelegate = WndProcImpl;
        var wndProcPtr = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate);

        var className = $"ScreenSnap_Hotkey_{Guid.NewGuid():N}";
        var wcex = new NativeMethods.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = wndProcPtr,
            hInstance = NativeMethods.GetModuleHandle(null),
            lpszClassName = className
        };

        var regAtom = NativeMethods.RegisterClassEx(ref wcex);
        if (regAtom == 0)
        {
            _readyEvent.Set();
            return;
        }

        _hwnd = NativeMethods.CreateWindowEx(
            0, className, "ScreenSnapHotkey", 0,
            0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, NativeMethods.GetModuleHandle(null), IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            _readyEvent.Set();
            return;
        }

        // RegisterHotKey MUST be called from the same thread that owns the window
        Registered = NativeMethods.RegisterHotKey(_hwnd, HOTKEY_ID, NativeMethods.MOD_NONE, NativeMethods.VK_F11);
        _readyEvent.Set();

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

        if (Registered)
        {
            NativeMethods.UnregisterHotKey(_hwnd, HOTKEY_ID);
            Registered = false;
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
        _cts.Cancel();
        _cts.Dispose();
    }
}
