# ScreenSnap Design Spec

## Overview

ScreenSnap is a Windows background application that captures full-screen screenshots via F12 hotkey, inspired by Steam's screenshot feature. It runs in the system tray, captures each monitor independently, saves PNG files directly without confirmation, and supports CLI invocation for external program integration.

**Target platform:** Windows 10/11 x64
**Technology:** .NET 8 Console App + WinRT interop

---

## Architecture

```
ScreenSnap.exe (background process, no window)
├── HotkeyManager      ── F12 global hotkey via RegisterHotKey
├── CaptureEngine       ── Windows.Graphics.Capture per monitor
├── FileManager         ── PNG → %USERPROFILE%\Pictures\ScreenSnap\<timestamp>_Display<N>.png
├── SoundPlayer         ── Shutter WAV (embedded resource, async playback)
├── TrayManager         ── System tray icon + context menu
├── PipeServer          ── Named pipe for CLI and single-instance enforcement
├── AutoStartManager    ── Registry HKCU Run key read/write
└── Program             ── Entry point, routing, message pump
```

Communication flow:

```
F12 keypress ──→ HotkeyManager ──→ CaptureEngine ──→ FileManager ──→ TrayManager (see if notification)
Pipe command ──→ PipeServer    ──→ CaptureEngine ──→ FileManager ──→ response via Pipe
```

---

## Core Components

### 1. HotkeyManager

- P/Invoke `RegisterHotKey` with id=1, fsModifiers=0, vk=0x7B (VK_F12)
- Runs a classic Win32 message pump (`GetMessage` / `PeekMessage`) on a dedicated thread
- On `WM_HOTKEY` (0x0312), fires the capture pipeline
- On startup, if registration fails, bubbles a tray warning: "F12 is occupied by another program"

### 2. CaptureEngine

Uses `Windows.Graphics.Capture` via WinRT interop (C#/WinRT or direct COM):

```
For each monitor (EnumDisplayMonitors):
  1. Create GraphicsCaptureItem from monitor HMONITOR
  2. Create Direct3D11CaptureFramePool (single-frame mode)
  3. Create GraphicsCaptureSession, start capture
  4. Wait for first frame to arrive (FrameArrived event)
  5. Copy texture → software bitmap
  6. Encode as PNG (System.Drawing or SkiaSharp)
  7. Close session and release resources
```

- All monitors captured in parallel (Task.WhenAll)
- Single frame capture — no continuous streaming, minimal resource usage
- Captures GPU-composited final frame, works with DirectX/Vulkan games, video players, fullscreen apps

### 3. FileManager

- Save directory: `%USERPROFILE%\Pictures\ScreenSnap\`
- Filename: `YYYY-MM-DD_HH-mm-ss_Display1.png`, `YYYY-MM-DD_HH-mm-ss_Display2.png`, ...
- Creates directory on first run if it doesn't exist
- Writes PNG files in parallel for multi-monitor captures

### 4. SoundPlayer

- Shutter sound WAV embedded as resource in the assembly
- Played via `winmm.dll` `PlaySound` with `SND_ASYNC`
- Non-blocking, does not delay screenshot pipeline

### 5. TrayManager

Context menu structure:

```
┌─────────────────────────┐
│ 📁 Open Screenshot Folder│
│ 🖼 Recent Screenshots    │  ← submenu, last 5 files, click to open with default viewer
├─────────────────────────┤
│ ☑ Auto-start            │  ← check state, toggle on click
├─────────────────────────┤
│ ❌ Exit                  │
└─────────────────────────┘
```

- Double-click tray icon: open screenshot folder
- On first launch, shows tray balloon tip: "ScreenSnap is ready. Press F12 to capture."
- `Recent Screenshots` submenu holds last 5 paths in memory (runtime only, not persisted)

### 6. PipeServer

- Named pipe: `\\.\pipe\ScreenSnap`
- Runs on a background thread, blocking `WaitForConnection` loop
- Single-instance enforcement: on startup, if another instance exists, sends CLI arguments to it via pipe and exits
- Commands (plain text, newline-terminated):
  - `screenshot` — trigger capture, response is pipe-separated file paths or `ERROR:<message>`
  - `screenshot <custom_path>` — capture to specified directory
  - `exit` — gracefully shutdown

CLI usage:
```
ScreenSnap.exe                    → Start tray instance (or bring existing to foreground)
ScreenSnap.exe /screenshot        → Trigger capture on running instance
ScreenSnap.exe /screenshot C:\tmp → Trigger capture to custom directory
ScreenSnap.exe /exit              → Shutdown running instance
```

### 7. AutoStartManager

- Registry path: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`
- Value name: `ScreenSnap`
- Value: full path to `ScreenSnap.exe` (background, no console)
- Enable/disable via tray menu toggle
- First-run install handled by `install.bat`

---

## Error Handling

| Scenario | Response |
|----------|----------|
| F12 occupied by another program | Tray balloon warning on startup |
| Screenshot capture fails (GPU driver issue) | Tray balloon: "Screenshot failed", no crash |
| Save directory creation fails | Tray balloon with error detail |
| Pipe connection fails (CLI) | Console stderr output, exit code 1 |
| Already running (duplicate start) | Forward args to existing instance via pipe, exit |

---

## Installation

`install.bat`:
1. Copy published binaries to `%LocalAppData%\ScreenSnap\`
2. Write auto-start registry key
3. Create desktop shortcut
4. Launch the application

Uninstall: delete the `%LocalAppData%\ScreenSnap\` folder, remove registry key.

---

## Non-Goals (YAGNI)

- No GUI settings window (tray menu + CLI are sufficient)
- No hotkey customization (F12 fixed)
- No image format selection (PNG always)
- No cloud upload / sharing
- No screenshot annotation or editing
- No update checker
