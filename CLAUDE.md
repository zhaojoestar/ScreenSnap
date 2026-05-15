# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Build & Deploy

```bash
# Publish (self-contained single .exe)
dotnet publish src/ScreenSnap/ScreenSnap.csproj -c Release

# Install (build + copy to %LocalAppData%\ScreenSnap + create shortcut)
install.bat

# Uninstall
uninstall.bat
```

Output: `src/ScreenSnap/bin/Release/net8.0-windows10.0.19041.0/win-x64/publish/ScreenSnap.exe`

Target framework: `net8.0-windows10.0.19041.0` (Windows-only, WinRT APIs). Self-contained, single-file publish. No test project exists.

## Architecture

**ScreenSnap** is a Windows system-tray screenshot tool. Press F12 to capture all monitors; PNGs are saved to `%USERPROFILE%\Pictures\ScreenSnap\<timestamp>_Display<n>.png`.

### Startup flow (`Program.cs` — composition root)

1. If CLI args detected (`/screenshot [path]`, `/exit`): connect to running instance via named pipe and forward the command, then exit.
2. Otherwise: acquire global mutex `Global\ScreenSnap_Primary` for single-instance enforcement, then start all services.

### Component map

| Component | Role |
|---|---|
| `Program.cs` | Composition root — wires callbacks, handles startup, logs to `%LocalAppData%\ScreenSnap\screensnap.log` |
| `CommandLine.cs` | Parses CLI args into `ParsedArgs` |
| `PipeServer.cs` | Named pipe IPC (`ScreenSnap`). `Start()` runs server loop on thread pool; `TryConnectAsClient()` used by CLI mode. Protocols: `screenshot [path]`, `exit` |
| `CaptureEngine.cs` | Enumerates monitors via `EnumDisplayMonitors`, captures each to `Bitmap` via `Graphics.CopyFromScreen` on the thread pool |
| `HotkeyManager.cs` | Low-level keyboard hook (`SetWindowsHookEx` + `WH_KEYBOARD_LL`) on a dedicated STA thread. Hook observes F12 without consuming it, so it coexists with other apps that also use F12. Filters out key repeats |
| `TrayManager.cs` | System tray icon + context menu on a dedicated STA thread. Menu: Open folder, Recent screenshots (last 5), Auto-start toggle, Exit. Double-click opens folder |
| `FileManager.cs` | Saves `Bitmap` as PNG. Default path: `Pictures\ScreenSnap\<yyyy-MM-dd_HH-mm-ss>_Display<N>.png`. Accepts custom directory |
| `SoundPlayer.cs` | Generates WAV in-memory (dual-tone 1200Hz+600Hz with exponential decay), plays via `winmm.dll!PlaySound` |
| `AutoStartManager.cs` | Reads/writes `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\ScreenSnap` |
| `NativeMethods.cs` | All P/Invoke declarations, Win32 structs (`MSG`, `RECT`, `NOTIFYICONDATA`, `MONITORINFOEX`, `WNDCLASSEX`), and constants. Uses `internal static partial` with manual DllImport (no CsWin32 source generator) |
| `Models.cs` | Shared types: `PipeCommandType` enum, `ParsedArgs`, `ScreenshotResult`, `MonitorInfo` records |

### Key patterns

- **Manual Win32 message pumps**: `HotkeyManager` runs a PeekMessage/DispatchMessage loop on a dedicated STA thread (required for `WH_KEYBOARD_LL`). `TrayManager` creates a hidden window via `CreateWindowEx` + `RegisterClassEx` on its own STA thread for the tray icon.
- **Fire-and-forget**: Screenshot capture is dispatched via `Task.Run(() => CaptureAndSave(...))` — not awaited. Errors are logged and surfaced as tray balloons.
- **Mutex single-instance**: Named mutex `Global\ScreenSnap_Primary` prevents duplicate tray instances.
- **Best-effort sound**: Shutter sound is non-critical; errors are silently caught.

## Naming conventions

- Private fields: `_camelCase` with underscore prefix
- Constants: `SCREAMING_CASE` for Win32 constants, `PascalCase` for C# constants
- Private static fields: `_camelCase`
- Local variables: `camelCase`
- File-scoped namespaces (`namespace ScreenSnap;`)
