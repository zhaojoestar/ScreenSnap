using System.Runtime.InteropServices;

namespace ScreenSnap;

public class HotkeyManager : IDisposable
{
    private readonly Action _onHotkey;
    private readonly CancellationTokenSource _cts = new();
    private readonly ManualResetEventSlim _readyEvent = new(false);
    private IntPtr _hookHandle;
    private NativeMethods.LowLevelKeyboardProc? _hookDelegate;
    private Thread? _messageThread;

    public HotkeyManager(Action onHotkey)
    {
        _onHotkey = onHotkey;
    }

    public void Register()
    {
        _messageThread = new Thread(MessagePump)
        {
            Name = "HotkeyMessagePump",
            IsBackground = true
        };
        _messageThread.SetApartmentState(ApartmentState.STA);
        _messageThread.Start();

        _readyEvent.Wait(TimeSpan.FromSeconds(5));
    }

    private void MessagePump()
    {
        _hookDelegate = HookProc;
        _hookHandle = NativeMethods.SetWindowsHookEx(
            NativeMethods.WH_KEYBOARD_LL, _hookDelegate, IntPtr.Zero, 0);
        _readyEvent.Set();

        if (_hookHandle == IntPtr.Zero)
            return;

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

        if (_hookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }

    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var wm = (int)wParam;
            if (wm == NativeMethods.WM_KEYDOWN || wm == NativeMethods.WM_SYSKEYDOWN)
            {
                var kbd = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                // Ignore key repeats (bit 7 = transition state, 1 = key was already down)
                var isRepeat = (kbd.flags & 0x80) != 0;
                if (!isRepeat && kbd.vkCode == NativeMethods.VK_F12)
                {
                    _onHotkey();
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
