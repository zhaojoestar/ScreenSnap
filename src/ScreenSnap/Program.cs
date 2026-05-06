using System.Diagnostics;

namespace ScreenSnap;

internal class Program
{
    private static HotkeyManager? _hotkey;
    private static TrayManager? _tray;
    private static PipeServer? _pipeServer;
    private static FileManager? _fileManager;
    private static CaptureEngine? _captureEngine;
    private static SoundPlayer? _soundPlayer;
    private static AutoStartManager? _autoStart;
    private static readonly ManualResetEventSlim _exitSignal = new(false);
    private static Mutex? _appMutex;
    private static string? _logPath;

    private static void Log(string msg)
    {
        try
        {
            _logPath ??= Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenSnap", "screensnap.log");
            Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
            File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {msg}\n");
        }
        catch { }
    }

    private static void Main(string[] args)
    {
        var parsed = CommandLine.Parse(args);

        // CLI mode: forward to existing instance or fail
        if (parsed.Command != PipeCommandType.Unknown)
        {
            using var client = new PipeServer();
            if (client.TryConnectAsClient(parsed))
                return;

            Console.Error.WriteLine("ScreenSnap is not running. Start it without arguments first.");
            Environment.Exit(1);
        }

        // Single-instance enforcement for tray mode
        _appMutex = new Mutex(true, @"Global\ScreenSnap_Primary", out bool createdNew);
        if (!createdNew)
        {
            _appMutex.Dispose();
            return;
        }

        Log("ScreenSnap starting...");

        // Initialize components
        _fileManager = new FileManager();
        _soundPlayer = new SoundPlayer();
        _autoStart = new AutoStartManager();
        _captureEngine = new CaptureEngine();
        _captureEngine.Initialize();
        Log("Components initialized");

        // Start pipe server for CLI
        _pipeServer = new PipeServer(
            onScreenshot: path => Task.Run(() => CaptureAndSave(path)),
            onExit: () => _exitSignal.Set());
        _pipeServer.Start();
        Log("PipeServer started");

        // Start system tray
        _tray = new TrayManager(
            onOpenFolder: OpenScreenshotFolder,
            onOpenFile: OpenFile,
            onToggleAutoStart: ToggleAutoStart,
            isAutoStartEnabled: () => _autoStart.Enabled,
            onExit: () => _exitSignal.Set());
        _tray.Initialize();
        Log($"Tray initialized. HWND=0x{_tray.Handle:X8}");

        // Register F11 hotkey
        _hotkey = new HotkeyManager(() => Task.Run(() => CaptureAndSave(null)));
        var hotkeyOk = _hotkey.Register();
        Log($"Hotkey F11 registered={hotkeyOk}");

        if (!hotkeyOk)
        {
            _tray.ShowBalloon("ScreenSnap", "F11 is occupied by another program", NativeMethods.NIIF_WARNING);
        }
        else
        {
            _tray.ShowBalloon("ScreenSnap", "Ready - press F11 to capture", NativeMethods.NIIF_INFO);
        }

        Log("Waiting for hotkey/CLI...");
        // Wait for exit signal
        _exitSignal.Wait();
        Log("Exiting");
        Cleanup();
    }

    private static async Task CaptureAndSave(string? customPath)
    {
        Log("Screenshot triggered");
        try
        {
            var fm = customPath is not null ? new FileManager(customPath) : _fileManager!;
            var monitors = _captureEngine!.EnumerateMonitors();
            Log($"Found {monitors.Count} monitor(s)");

            foreach (var monitor in monitors)
            {
                var (path, _) = fm.GetSavePath(monitor.DisplayIndex, monitor.DeviceName);
                Log($"Capturing monitor {monitor.DisplayIndex}: {monitor.Bounds.Width}x{monitor.Bounds.Height}");
                var bitmap = await _captureEngine.CaptureMonitorAsync(monitor);

                if (bitmap is not null)
                {
                    await fm.SavePngAsync(bitmap, path);
                    _tray!.AddRecentFile(path);
                    Log($"Saved: {path} ({bitmap.Width}x{bitmap.Height})");
                    bitmap.Dispose();
                }
                else
                {
                    Log($"Monitor {monitor.DisplayIndex}: capture returned null");
                }
            }

            _soundPlayer!.PlayShutter();
            Log("Screenshot complete");
        }
        catch (Exception ex)
        {
            Log($"Screenshot FAILED: {ex}");
            _tray?.ShowBalloon("Screenshot Failed", ex.Message, NativeMethods.NIIF_ERROR);
        }
    }

    private static void OpenScreenshotFolder()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ScreenSnap");
        Directory.CreateDirectory(path);
        Process.Start("explorer.exe", path);
    }

    private static void OpenFile(string path)
    {
        Process.Start("explorer.exe", path);
    }

    private static void ToggleAutoStart()
    {
        _autoStart!.SetEnabled(!_autoStart.Enabled);
    }

    private static void Cleanup()
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        _pipeServer?.Dispose();
        _appMutex?.Dispose();
    }
}
