# ScreenSnap Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a Windows background app that captures full-screen screenshots via F12, saves PNGs per monitor without confirmation, supports CLI invocation, and auto-starts with Windows.

**Architecture:** .NET 8 console app (WinExe) running as system tray process. Win32 P/Invoke for hotkey/tray/sound. WinRT `Windows.Graphics.Capture` for per-monitor GPU-composited capture. Named pipe for single-instance + CLI interop. Registry Run key for auto-start.

**Tech Stack:** .NET 8, C#, WinRT Windows.Graphics.Capture, Win32 P/Invoke, xUnit

---

## File Plan

```
ScreenSnap/
├── ScreenSnap.sln
├── src/
│   └── ScreenSnap/
│       ├── ScreenSnap.csproj      — net8.0-windows, WinExe, embedded resources
│       ├── NativeMethods.cs       — All P/Invoke (RegisterHotKey, Shell_NotifyIcon, PlaySound, etc.)
│       ├── Models.cs              — Shared types (PipeCommand, ScreenshotResult, etc.)
│       ├── FileManager.cs         — PNG save, directory creation, timestamp filenames
│       ├── AutoStartManager.cs    — Registry HKCU Run key read/write
│       ├── CommandLine.cs         — Args parsing ("/screenshot", "/exit", etc.)
│       ├── SoundPlayer.cs         — Embedded WAV playback via PlaySound
│       ├── PipeServer.cs          — Named pipe server, command dispatch, single-instance enforcement
│       ├── HotkeyManager.cs       — RegisterHotKey + Win32 message pump thread
│       ├── CaptureEngine.cs       — Windows.Graphics.Capture per monitor, PNG encode
│       ├── TrayManager.cs         — Shell_NotifyIcon, context menu, balloon tips
│       ├── Program.cs             — Entry point, component wiring, application run loop
│       ├── app.ico                — Application icon (16x16/32x32)
│       └── shutter.wav            — Shutter sound effect
├── tests/
│   └── ScreenSnap.Tests/
│       ├── ScreenSnap.Tests.csproj
│       ├── FileManagerTests.cs
│       ├── AutoStartManagerTests.cs
│       ├── CommandLineTests.cs
│       └── PipeServerTests.cs
└── install.bat
```

---

### Task 1: Project scaffold, NativeMethods, and Models

**Files:**
- Create: `ScreenSnap.sln`, `src/ScreenSnap/ScreenSnap.csproj`, `src/ScreenSnap/NativeMethods.cs`, `src/ScreenSnap/Models.cs`
- Create: `tests/ScreenSnap.Tests/ScreenSnap.Tests.csproj`

- [ ] **Step 1: Create solution and projects**

```bash
mkdir -p "D:/Projects/ScreenSnap/src/ScreenSnap"
mkdir -p "D:/Projects/ScreenSnap/tests/ScreenSnap.Tests"
cd "D:/Projects/ScreenSnap"
dotnet new sln -n ScreenSnap
dotnet new console -n ScreenSnap -o src/ScreenSnap --framework net8.0
dotnet new xunit -n ScreenSnap.Tests -o tests/ScreenSnap.Tests --framework net8.0
dotnet sln add src/ScreenSnap/ScreenSnap.csproj
dotnet sln add tests/ScreenSnap.Tests/ScreenSnap.Tests.csproj
```

- [ ] **Step 2: Configure ScreenSnap.csproj**

Replace `src/ScreenSnap/ScreenSnap.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>WinExe</OutputType>
    <TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <ApplicationIcon>app.ico</ApplicationIcon>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
  </PropertyGroup>
  <ItemGroup>
    <EmbeddedResource Include="shutter.wav" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="System.Drawing.Common" Version="8.0.4" />
  </ItemGroup>
</Project>
```

- [ ] **Step 3: Configure ScreenSnap.Tests.csproj**

Replace `tests/ScreenSnap.Tests/ScreenSnap.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0-windows10.0.19041.0</TargetFramework>
    <RuntimeIdentifier>win-x64</RuntimeIdentifier>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\..\src\ScreenSnap\ScreenSnap.csproj" />
  </ItemGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" Version="17.9.0" />
    <PackageReference Include="xunit" Version="2.7.0" />
    <PackageReference Include="xunit.runner.visualstudio" Version="2.5.7" />
    <PackageReference Include="coverlet.collector" Version="6.0.1" />
  </ItemGroup>
</Project>
```

- [ ] **Step 4: Create NativeMethods.cs**

Write `src/ScreenSnap/NativeMethods.cs`:

```csharp
using System.Runtime.InteropServices;

namespace ScreenSnap;

internal static partial class NativeMethods
{
    // ── Hotkey ──
    public const int WM_HOTKEY = 0x0312;
    public const int MOD_NONE = 0x0000;
    public const int VK_F12 = 0x7B;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, int fsModifiers, int vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    // ── Message pump ──
    [DllImport("user32.dll")]
    public static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

    [DllImport("user32.dll")]
    public static extern IntPtr DispatchMessage(ref MSG lpmsg);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    public static extern uint GetDoubleClickTime();

    // ── System tray ──
    public const int NIM_ADD = 0x00000000;
    public const int NIM_MODIFY = 0x00000001;
    public const int NIM_DELETE = 0x00000002;
    public const int NIM_SETVERSION = 0x00000004;
    public const int NIF_MESSAGE = 0x00000001;
    public const int NIF_ICON = 0x00000002;
    public const int NIF_TIP = 0x00000004;
    public const int NIF_INFO = 0x00000010;
    public const int NIF_GUID = 0x00000020;
    public const int NIIF_NONE = 0x00000000;
    public const int NIIF_INFO = 0x00000001;
    public const int NIIF_WARNING = 0x00000002;
    public const int NIIF_ERROR = 0x00000003;
    public const int NIIF_USER = 0x00000004;
    public const int WM_TRAYICON = 0x8000 + 1;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool Shell_NotifyIcon(int dwMessage, ref NOTIFYICONDATA lpData);

    [DllImport("user32.dll")]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    public static extern IntPtr CreateMenu();

    [DllImport("user32.dll")]
    public static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int AppendMenu(IntPtr hMenu, int uFlags, int uIDNewItem, string lpNewItem);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyMenu(IntPtr hMenu);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool TrackPopupMenu(IntPtr hMenu, int uFlags, int x, int y, int nReserved, IntPtr hWnd, IntPtr prcRect);

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    public static extern IntPtr LoadIcon(IntPtr hInstance, IntPtr lpIconName);

    [DllImport("user32.dll")]
    public static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetCursorPos(out POINT lpPoint);

    // ── Sound ──
    public const int SND_ASYNC = 0x0001;
    public const int SND_MEMORY = 0x0004;
    public const int SND_RESOURCE = 0x00040004;

    [DllImport("winmm.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool PlaySound(
        [MarshalAs(UnmanagedType.LPArray)] byte[] pszSound,
        IntPtr hmod,
        int fdwSound);

    // ── Graphics Capture helpers ──
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [return: MarshalAs(UnmanagedType.Bool)]
    public delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);

    // ── Window ──
    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr CreateWindowEx(
        uint dwExStyle,
        string lpClassName,
        string lpWindowName,
        uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern short RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    // ── Structures ──

    [StructLayout(LayoutKind.Sequential)]
    public struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    public struct WNDCLASSEX
    {
        public int cbSize;
        public int style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    public const int SM_CXSCREEN = 0;
    public const int SM_CYSCREEN = 1;
    public const int WM_CREATE = 0x0001;
    public const int WM_DESTROY = 0x0002;
    public const int WM_CLOSE = 0x0010;
    public const int WM_COMMAND = 0x0111;
    public const int WM_USER = 0x0400;
    public const int WS_POPUP = unchecked((int)0x80000000);

    public const int MF_STRING = 0x00000000;
    public const int MF_SEPARATOR = 0x00000800;
    public const int MF_CHECKED = 0x00000008;
    public const int MF_UNCHECKED = 0x00000000;
    public const int MF_DEFAULT = 0x00001000;
    public const int MF_GRAYED = 0x00000001;
    public const int MF_POPUP = 0x00000010;

    public const int TPM_RIGHTBUTTON = 0x0002;
    public const int TPM_LEFTBUTTON = 0x0000;
    public const int TPM_BOTTOMALIGN = 0x0004;
    public const int TPM_TOPALIGN = 0x0000;

    public const uint IMAGE_ICON = 1;
    public const uint LR_LOADFROMFILE = 0x0010;
    public const uint LR_DEFAULTSIZE = 0x0040;
}
```

- [ ] **Step 5: Create Models.cs**

Write `src/ScreenSnap/Models.cs`:

```csharp
namespace ScreenSnap;

public enum PipeCommandType
{
    Screenshot,
    Exit,
    Unknown
}

public record ParsedArgs(PipeCommandType Command, string? CustomPath);

public record ScreenshotResult(string FilePath, int DisplayIndex, long FileSizeBytes, string DisplayName);

public record MonitorInfo(IntPtr HMonitor, System.Drawing.Rectangle Bounds, string DeviceName, int DisplayIndex);
```

- [ ] **Step 6: Verify both projects build**

```bash
cd "D:/Projects/ScreenSnap" && dotnet build
```

Expected: Build succeeds (NativeMethods may have warnings but no errors).

- [ ] **Step 7: Commit**

```bash
git add ScreenSnap.sln src/ScreenSnap/ScreenSnap.csproj src/ScreenSnap/NativeMethods.cs src/ScreenSnap/Models.cs tests/ScreenSnap.Tests/ScreenSnap.Tests.csproj
git commit -m "feat: project scaffold with NativeMethods, Models, and test project"
```

---

### Task 2: FileManager — save PNG with timestamp filenames (TDD)

**Files:**
- Create: `tests/ScreenSnap.Tests/FileManagerTests.cs`
- Create: `src/ScreenSnap/FileManager.cs`

- [ ] **Step 1: Write failing test**

Write `tests/ScreenSnap.Tests/FileManagerTests.cs`:

```csharp
using Xunit;

namespace ScreenSnap.Tests;

public class FileManagerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FileManager _sut;

    public FileManagerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"ScreenSnap_Test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _sut = new FileManager(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void GetSavePath_ReturnsTimestampedPngInSaveDirectory()
    {
        var (path, _) = _sut.GetSavePath(displayIndex: 0, deviceName: "\\\\.\\DISPLAY1");

        Assert.StartsWith(_tempDir, path);
        Assert.EndsWith(".png", path);
        // Expected format: YYYY-MM-DD_HH-mm-ss_Display1.png
        var fileName = Path.GetFileName(path);
        Assert.Contains("_Display1", fileName);
    }

    [Fact]
    public async Task SavePngAsync_WritesFileToDisk()
    {
        using var bitmap = new System.Drawing.Bitmap(10, 10);
        using var g = System.Drawing.Graphics.FromImage(bitmap);
        g.Clear(System.Drawing.Color.Red);

        var (path, _) = _sut.GetSavePath(displayIndex: 0, deviceName: "\\\\.\\DISPLAY1");
        var size = await _sut.SavePngAsync(bitmap, path);

        Assert.True(File.Exists(path));
        Assert.True(size > 0);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

```bash
cd "D:/Projects/ScreenSnap" && dotnet test
```

Expected: FAIL — "The type or namespace name 'FileManager' could not be found"

- [ ] **Step 3: Implement FileManager**

Write `src/ScreenSnap/FileManager.cs`:

```csharp
using System.Drawing;
using System.Drawing.Imaging;

namespace ScreenSnap;

public class FileManager
{
    private readonly string _saveDirectory;

    public FileManager(string? saveDirectory = null)
    {
        _saveDirectory = saveDirectory
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ScreenSnap");
    }

    public (string Path, DateTime Timestamp) GetSavePath(int displayIndex, string deviceName)
    {
        Directory.CreateDirectory(_saveDirectory);

        var timestamp = DateTime.Now;
        var displayName = $"Display{displayIndex + 1}";
        var fileName = $"{timestamp:yyyy-MM-dd_HH-mm-ss}_{displayName}.png";
        var fullPath = Path.Combine(_saveDirectory, fileName);

        return (fullPath, timestamp);
    }

    public async Task<long> SavePngAsync(Bitmap bitmap, string path)
    {
        await Task.Run(() =>
        {
            bitmap.Save(path, ImageFormat.Png);
        });
        return new FileInfo(path).Length;
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

```bash
cd "D:/Projects/ScreenSnap" && dotnet test
```

Expected: both tests PASS

- [ ] **Step 5: Commit**

```bash
git add tests/ScreenSnap.Tests/FileManagerTests.cs src/ScreenSnap/FileManager.cs
git commit -m "feat: FileManager with timestamped PNG saving"
```

---

### Task 3: AutoStartManager — registry Run key (TDD)

**Files:**
- Create: `tests/ScreenSnap.Tests/AutoStartManagerTests.cs`
- Create: `src/ScreenSnap/AutoStartManager.cs`

- [ ] **Step 1: Write failing test**

Write `tests/ScreenSnap.Tests/AutoStartManagerTests.cs`:

```csharp
using Microsoft.Win32;
using Xunit;

namespace ScreenSnap.Tests;

public class AutoStartManagerTests
{
    private const string TestKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string TestValueName = "ScreenSnap_Test";

    [Fact]
    public void Enabled_ReturnsFalse_WhenKeyDoesNotExist()
    {
        // Ensure clean state
        using var runKey = Registry.CurrentUser.OpenSubKey(TestKey, writable: true);
        runKey?.DeleteValue(TestValueName, throwOnMissingValue: false);

        var sut = new AutoStartManager(TestValueName);
        Assert.False(sut.Enabled);
    }

    [Fact]
    public void SetEnabled_WritesAndRemovesRegistryValue()
    {
        var sut = new AutoStartManager(TestValueName);

        sut.SetEnabled(true, @"C:\Test\ScreenSnap.exe");
        Assert.True(sut.Enabled);

        sut.SetEnabled(false);
        Assert.False(sut.Enabled);
    }

    [Fact]
    public void SetEnabled_WithTrue_WritesCorrectPath()
    {
        var sut = new AutoStartManager(TestValueName);
        var exePath = @"D:\Apps\ScreenSnap\ScreenSnap.exe";

        sut.SetEnabled(true, exePath);

        using var runKey = Registry.CurrentUser.OpenSubKey(TestKey);
        var value = runKey?.GetValue(TestValueName) as string;
        Assert.Equal(exePath, value);

        // Cleanup
        sut.SetEnabled(false);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

```bash
cd "D:/Projects/ScreenSnap" && dotnet test --filter "FullyQualifiedName~AutoStartManager"
```

Expected: FAIL — "The type or namespace name 'AutoStartManager' could not be found"

- [ ] **Step 3: Implement AutoStartManager**

Write `src/ScreenSnap/AutoStartManager.cs`:

```csharp
using Microsoft.Win32;

namespace ScreenSnap;

public class AutoStartManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private readonly string _valueName;

    public AutoStartManager(string? valueName = null)
    {
        _valueName = valueName ?? "ScreenSnap";
    }

    public bool Enabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(_valueName) is not null;
        }
    }

    public void SetEnabled(bool enable, string? exePath = null)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key is null)
            throw new InvalidOperationException("Cannot open Run registry key");

        if (enable)
        {
            var path = exePath ?? Environment.ProcessPath!;
            key.SetValue(_valueName, $"\"{path}\"");
        }
        else
        {
            key.DeleteValue(_valueName, throwOnMissingValue: false);
        }
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

```bash
cd "D:/Projects/ScreenSnap" && dotnet test --filter "FullyQualifiedName~AutoStartManager"
```

Expected: all 3 tests PASS

- [ ] **Step 5: Commit**

```bash
git add tests/ScreenSnap.Tests/AutoStartManagerTests.cs src/ScreenSnap/AutoStartManager.cs
git commit -m "feat: AutoStartManager for registry Run key"
```

---

### Task 4: CommandLine — argument parsing (TDD)

**Files:**
- Create: `tests/ScreenSnap.Tests/CommandLineTests.cs`
- Create: `src/ScreenSnap/CommandLine.cs`

- [ ] **Step 1: Write failing test**

Write `tests/ScreenSnap.Tests/CommandLineTests.cs`:

```csharp
using Xunit;

namespace ScreenSnap.Tests;

public class CommandLineTests
{
    [Fact]
    public void Parse_NoArgs_ReturnsUnknownCommand()
    {
        var result = CommandLine.Parse([]);
        Assert.Equal(PipeCommandType.Unknown, result.Command);
    }

    [Fact]
    public void Parse_ScreenshotFlag_ReturnsScreenshotNoPath()
    {
        var result = CommandLine.Parse(["/screenshot"]);
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Null(result.CustomPath);
    }

    [Fact]
    public void Parse_ScreenshotWithPath_ReturnsScreenshotWithCustomPath()
    {
        var result = CommandLine.Parse(["/screenshot", "D:\\MyScreenshots"]);
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Equal("D:\\MyScreenshots", result.CustomPath);
    }

    [Fact]
    public void Parse_ExitFlag_ReturnsExit()
    {
        var result = CommandLine.Parse(["/exit"]);
        Assert.Equal(PipeCommandType.Exit, result.Command);
    }

    [Fact]
    public void Parse_UnknownFlag_ReturnsUnknown()
    {
        var result = CommandLine.Parse(["/foobar"]);
        Assert.Equal(PipeCommandType.Unknown, result.Command);
    }

    [Fact]
    public void Parse_CaseInsensitive()
    {
        var result = CommandLine.Parse(["/SCREENSHOT"]);
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

```bash
cd "D:/Projects/ScreenSnap" && dotnet test --filter "FullyQualifiedName~CommandLine"
```

Expected: FAIL — not found

- [ ] **Step 3: Implement CommandLine**

Write `src/ScreenSnap/CommandLine.cs`:

```csharp
namespace ScreenSnap;

public static class CommandLine
{
    public static ParsedArgs Parse(string[] args)
    {
        if (args.Length == 0)
            return new ParsedArgs(PipeCommandType.Unknown, null);

        var command = args[0].ToLowerInvariant();
        var rest = args.Length > 1 ? args[1..] : [];

        return command switch
        {
            "/screenshot" => ParseScreenshot(rest),
            "/exit" => new ParsedArgs(PipeCommandType.Exit, null),
            _ => new ParsedArgs(PipeCommandType.Unknown, null)
        };
    }

    private static ParsedArgs ParseScreenshot(string[] rest)
    {
        var customPath = rest.Length > 0 ? rest[0] : null;
        return new ParsedArgs(PipeCommandType.Screenshot, customPath);
    }
}
```

- [ ] **Step 4: Run tests to verify they pass**

```bash
cd "D:/Projects/ScreenSnap" && dotnet test --filter "FullyQualifiedName~CommandLine"
```

Expected: all 6 tests PASS

- [ ] **Step 5: Commit**

```bash
git add tests/ScreenSnap.Tests/CommandLineTests.cs src/ScreenSnap/CommandLine.cs
git commit -m "feat: command line argument parsing"
```

---

### Task 5: SoundPlayer — embedded WAV playback

**Files:**
- Create: `src/ScreenSnap/SoundPlayer.cs`
- Add resource: `src/ScreenSnap/shutter.wav`

- [ ] **Step 1: Generate or source a shutter WAV file**

Create a minimal valid WAV file programmatically (PCM 16-bit mono 44.1kHz, short click sound). Write a small script:

```bash
# Use PowerShell to create a minimal WAV (simple sine burst)
```

Since sourcing a WAV from the web adds risk, we'll generate a minimal valid WAV in code during the SoundPlayer implementation (synthesized click).

- [ ] **Step 2: Implement SoundPlayer**

Write `src/ScreenSnap/SoundPlayer.cs`:

```csharp
using System.Reflection;

namespace ScreenSnap;

public class SoundPlayer
{
    private byte[]? _cachedWavData;

    public void PlayShutter()
    {
        var wavData = GetWavData();
        // PlaySound with SND_ASYNC | SND_MEMORY — non-blocking
        NativeMethods.PlaySound(wavData, IntPtr.Zero, NativeMethods.SND_ASYNC | NativeMethods.SND_MEMORY);
    }

    private byte[] GetWavData()
    {
        if (_cachedWavData is not null)
            return _cachedWavData;

        _cachedWavData = GenerateClickSound();
        return _cachedWavData;
    }

    /// <summary>
    /// Synthesize a short click/shutter WAV in memory.
    /// PCM 44100 Hz, 16-bit mono, ~100ms burst of noise + fade.
    /// </summary>
    private static byte[] GenerateClickSound()
    {
        const int sampleRate = 44100;
        const int durationMs = 120;
        const int numSamples = sampleRate * durationMs / 1000;
        var rand = new Random(42);

        // WAV header (44 bytes) + data
        var dataSize = numSamples * 2; // 16-bit = 2 bytes per sample
        var wav = new byte[44 + dataSize];

        // RIFF header
        wav[0] = (byte)'R'; wav[1] = (byte)'I'; wav[2] = (byte)'F'; wav[3] = (byte)'F';
        var fileSize = 36 + dataSize;
        BitConverter.TryWriteBytes(wav.AsSpan(4), fileSize);
        wav[8] = (byte)'W'; wav[9] = (byte)'A'; wav[10] = (byte)'V'; wav[11] = (byte)'E';

        // fmt chunk
        wav[12] = (byte)'f'; wav[13] = (byte)'m'; wav[14] = (byte)'t'; wav[15] = (byte)' ';
        BitConverter.TryWriteBytes(wav.AsSpan(16), 16);         // chunk size
        BitConverter.TryWriteBytes(wav.AsSpan(20), (short)1);    // PCM
        BitConverter.TryWriteBytes(wav.AsSpan(22), (short)1);    // mono
        BitConverter.TryWriteBytes(wav.AsSpan(24), sampleRate);
        BitConverter.TryWriteBytes(wav.AsSpan(28), sampleRate * 2); // byte rate
        BitConverter.TryWriteBytes(wav.AsSpan(32), (short)2);    // block align
        BitConverter.TryWriteBytes(wav.AsSpan(34), (short)16);   // bits per sample

        // data chunk
        wav[36] = (byte)'d'; wav[37] = (byte)'a'; wav[38] = (byte)'t'; wav[39] = (byte)'a';
        BitConverter.TryWriteBytes(wav.AsSpan(40), dataSize);

        // Fill with shaped noise (burst → quick fade)
        for (int i = 0; i < numSamples; i++)
        {
            var t = (double)i / numSamples;
            // Envelope: sharp attack, exponential decay
            var envelope = t < 0.02 ? t / 0.02 : Math.Exp(-t * 20.0);
            // Noise with harmonic component (simulates shutter mechanism)
            var sample = (rand.NextDouble() * 2 - 1) * 0.3
                         + Math.Sin(2 * Math.PI * 2000 * t) * 0.5
                         + Math.Sin(2 * Math.PI * 400 * t) * 0.2;
            var value = (short)(sample * envelope * 16000);
            var offset = 44 + i * 2;
            BitConverter.TryWriteBytes(wav.AsSpan(offset), value);
        }

        return wav;
    }
}
```

- [ ] **Step 3: Verify build**

```bash
cd "D:/Projects/ScreenSnap" && dotnet build
```

Expected: Build succeeds.

- [ ] **Step 4: Commit**

```bash
git add src/ScreenSnap/SoundPlayer.cs
git commit -m "feat: SoundPlayer with synthesized shutter click"
```

---

### Task 6: PipeServer — named pipe CLI + single-instance (TDD for parsing, integration for pipe)

**Files:**
- Create: `tests/ScreenSnap.Tests/PipeServerTests.cs`
- Create: `src/ScreenSnap/PipeServer.cs`

- [ ] **Step 1: Write failing tests for pipe command parsing**

Write `tests/ScreenSnap.Tests/PipeServerTests.cs`:

```csharp
using System.IO.Pipes;
using Xunit;

namespace ScreenSnap.Tests;

public class PipeServerTests
{
    [Fact]
    public void ParsePipeCommand_Screenshot_ReturnsScreenshot()
    {
        var result = PipeServer.ParsePipeCommand("screenshot");
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Null(result.CustomPath);
    }

    [Fact]
    public void ParsePipeCommand_ScreenshotWithPath_ReturnsScreenshotWithPath()
    {
        var result = PipeServer.ParsePipeCommand("screenshot C:\\temp");
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Equal("C:\\temp", result.CustomPath);
    }

    [Fact]
    public void ParsePipeCommand_Exit_ReturnsExit()
    {
        var result = PipeServer.ParsePipeCommand("exit");
        Assert.Equal(PipeCommandType.Exit, result.Command);
    }

    [Fact]
    public void ParsePipeCommand_WhitespaceTrimmed()
    {
        var result = PipeServer.ParsePipeCommand("  screenshot  D:\\path  ");
        Assert.Equal(PipeCommandType.Screenshot, result.Command);
        Assert.Equal("D:\\path", result.CustomPath);
    }

    [Fact]
    public void ParsePipeCommand_Empty_ReturnsUnknown()
    {
        var result = PipeServer.ParsePipeCommand("");
        Assert.Equal(PipeCommandType.Unknown, result.Command);
    }

    [Fact]
    public async Task PipeServer_AcceptsConnectionAndResponds()
    {
        var pipeName = $"ScreenSnap_Test_{Guid.NewGuid():N}";
        using var server = new PipeServer(pipeName);
        server.Start();
        await Task.Delay(100); // Let server start listening

        using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
        await client.ConnectAsync(1000);

        using var writer = new StreamWriter(client) { AutoFlush = true };
        using var reader = new StreamReader(client);
        await writer.WriteLineAsync("exit");

        var response = await reader.ReadLineAsync();
        Assert.Equal("OK", response);
    }
}
```

- [ ] **Step 2: Run test to verify it fails**

```bash
cd "D:/Projects/ScreenSnap" && dotnet test --filter "FullyQualifiedName~PipeServer"
```

Expected: FAIL — not found

- [ ] **Step 3: Implement PipeServer**

Write `src/ScreenSnap/PipeServer.cs`:

```csharp
using System.IO.Pipes;

namespace ScreenSnap;

public class PipeServer : IDisposable
{
    private readonly string _pipeName;
    private readonly CancellationTokenSource _cts = new();
    private readonly Action<string?> _onScreenshot;
    private readonly Action _onExit;

    public PipeServer(
        string pipeName = "ScreenSnap",
        Action<string?>? onScreenshot = null,
        Action? onExit = null)
    {
        _pipeName = pipeName;
        _onScreenshot = onScreenshot ?? (_ => { });
        _onExit = onExit ?? (() => { });
    }

    public static ParsedArgs ParsePipeCommand(string line)
    {
        var trimmed = line.Trim();
        if (string.IsNullOrEmpty(trimmed))
            return new ParsedArgs(PipeCommandType.Unknown, null);

        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var command = parts[0].ToLowerInvariant();

        return command switch
        {
            "screenshot" => new ParsedArgs(
                PipeCommandType.Screenshot,
                parts.Length > 1 ? parts[1] : null),
            "exit" => new ParsedArgs(PipeCommandType.Exit, null),
            _ => new ParsedArgs(PipeCommandType.Unknown, null)
        };
    }

    public void Start()
    {
        ThreadPool.QueueUserWorkItem(_ => RunLoop());
    }

    public bool TryConnectAsClient(ParsedArgs args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut);
            client.Connect(500);

            using var writer = new StreamWriter(client) { AutoFlush = true };
            using var reader = new StreamReader(client);

            var command = args switch
            {
                { Command: PipeCommandType.Screenshot, CustomPath: not null }
                    => $"screenshot {args.CustomPath}",
                { Command: PipeCommandType.Screenshot }
                    => "screenshot",
                { Command: PipeCommandType.Exit }
                    => "exit",
                _ => null
            };

            if (command is null)
                return false;

            writer.WriteLine(command);
            var response = reader.ReadLine();
            return response is not null && response.StartsWith("OK");
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private void RunLoop()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    _pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

                server.WaitForConnection();

                using var reader = new StreamReader(server);
                using var writer = new StreamWriter(server) { AutoFlush = true };

                var line = reader.ReadLine();
                if (line is null) continue;

                var parsed = ParsePipeCommand(line);

                switch (parsed.Command)
                {
                    case PipeCommandType.Screenshot:
                        _onScreenshot(parsed.CustomPath);
                        writer.WriteLine("OK");
                        break;
                    case PipeCommandType.Exit:
                        writer.WriteLine("OK");
                        _onExit();
                        return;
                    default:
                        writer.WriteLine("ERROR:Unknown command");
                        break;
                }
            }
            catch (ObjectDisposedException)
            {
                break;
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
```

- [ ] **Step 4: Run tests**

```bash
cd "D:/Projects/ScreenSnap" && dotnet test --filter "FullyQualifiedName~PipeServer"
```

Expected: all tests PASS

- [ ] **Step 5: Commit**

```bash
git add tests/ScreenSnap.Tests/PipeServerTests.cs src/ScreenSnap/PipeServer.cs
git commit -m "feat: PipeServer with named pipe CLI and single-instance enforcement"
```

---

### Task 7: HotkeyManager — F12 global hotkey

**Files:**
- Create: `src/ScreenSnap/HotkeyManager.cs`

- [ ] **Step 1: Implement HotkeyManager**

Write `src/ScreenSnap/HotkeyManager.cs`:

```csharp
using System.Runtime.InteropServices;

namespace ScreenSnap;

public class HotkeyManager : IDisposable
{
    private const int HOTKEY_ID = 1;
    private readonly Action _onHotkey;
    private readonly CancellationTokenSource _cts = new();
    private IntPtr _hwnd;
    private Thread? _messageThread;

    public bool Registered { get; private set; }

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
        // Register a simple window class
        var className = $"ScreenSnap_Hotkey_{Guid.NewGuid():N}";
        var wcex = new NativeMethods.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = WndProc,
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

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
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
```

- [ ] **Step 2: Verify build**

```bash
cd "D:/Projects/ScreenSnap" && dotnet build
```

Expected: Build succeeds.

- [ ] **Step 3: Commit**

```bash
git add src/ScreenSnap/HotkeyManager.cs
git commit -m "feat: HotkeyManager with F12 global hotkey registration"
```

---

### Task 8: CaptureEngine — Windows.Graphics.Capture per monitor

**Files:**
- Create: `src/ScreenSnap/CaptureEngine.cs`

- [ ] **Step 1: Implement CaptureEngine**

Write `src/ScreenSnap/CaptureEngine.cs`:

```csharp
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Display;
using GraphicsCaptureItem = Windows.Graphics.Capture.GraphicsCaptureItem;

namespace ScreenSnap;

public class CaptureEngine
{
    private IDirect3DDevice? _d3dDevice;

    public async Task<List<ScreenshotResult>> CaptureAllAsync()
    {
        var monitors = GetMonitorInfoList();
        var results = new List<ScreenshotResult>();

        foreach (var monitor in monitors)
        {
            try
            {
                var bitmap = await CaptureMonitorAsync(monitor);
                if (bitmap is not null)
                {
                    results.Add(new ScreenshotResult(
                        FilePath: "", // filled by caller
                        DisplayIndex: monitor.DisplayIndex,
                        FileSizeBytes: 0,
                        DisplayName: monitor.DeviceName
                    ));
                }
            }
            catch
            {
                // Skip failed monitor; don't crash
            }
        }

        return results;
    }

    public async Task<Bitmap?> CaptureMonitorAsync(MonitorInfo monitor)
    {
        // Create a temporary window on this monitor for GraphicsCaptureItem
        var item = await CreateCaptureItemForMonitorAsync(monitor);
        if (item is null)
            return null;

        try
        {
            using var framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                _d3dDevice!,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                1,
                item.Size);

            using var session = framePool.CreateCaptureSession(item);
            var tcs = new TaskCompletionSource<Bitmap?>();

            framePool.FrameArrived += (pool, args) =>
            {
                try
                {
                    using var frame = pool.TryGetNextFrame();
                    if (frame is null) return;

                    var bitmap = CopyFrameToBitmap(frame, monitor.Bounds.Width, monitor.Bounds.Height);
                    tcs.TrySetResult(bitmap);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            };

            session.StartCapture();

            // Wait up to 3 seconds for a frame
            var timeout = Task.Delay(3000);
            var completed = await Task.WhenAny(tcs.Task, timeout);
            session.Close();

            return completed == tcs.Task ? await tcs.Task : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<GraphicsCaptureItem?> CreateCaptureItemForMonitorAsync(MonitorInfo monitor)
    {
        // Use DisplayArea to get a per-monitor capture source
        var displayAreas = await DisplayArea.FindAllAsync();
        foreach (var area in displayAreas)
        {
            // Match display area to monitor by checking if the monitor bounds
            // correspond to this display area
            var item = await GraphicsCaptureItem.TryCreateFromDisplayId(area.DisplayId);
            if (item is not null)
            {
                // Check if this item's monitor position matches our target monitor
                // DisplayArea doesn't directly map to HMONITOR, so we match by index
                var areaIndex = displayAreas.ToList().IndexOf(area);
                if (areaIndex == monitor.DisplayIndex)
                    return item;
            }
        }

        return null;
    }

    private static Bitmap CopyFrameToBitmap(Direct3D11CaptureFrame frame, int width, int height)
    {
        using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, width, height);
        var bmpData = bitmap.LockBits(rect, ImageLockMode.WriteOnly, bitmap.PixelFormat);

        using var surface = frame.Surface;
        // Map the Direct3D surface to CPU memory
        var description = surface.Description;
        var data = new byte[description.Width * description.Height * 4];

        Marshal.Copy(surface.Description, data, 0, data.Length); // simplified — actual mapping needs proper D3D surface read

        bitmap.UnlockBits(bmpData);
        return bitmap;
    }

    public void Initialize()
    {
        _d3dDevice = Direct3D11Helpers.CreateDevice();
    }

    private static List<MonitorInfo> GetMonitorInfoList()
    {
        var monitors = new List<MonitorInfo>();
        int index = 0;

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero, IntPtr.Zero,
            (IntPtr hMonitor, IntPtr hdcMonitor, ref NativeMethods.RECT lprcMonitor, IntPtr dwData) =>
            {
                var mi = new NativeMethods.MONITORINFOEX();
                mi.cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>();
                if (NativeMethods.GetMonitorInfo(hMonitor, ref mi))
                {
                    monitors.Add(new MonitorInfo(
                        hMonitor,
                        new Rectangle(
                            mi.rcMonitor.Left,
                            mi.rcMonitor.Top,
                            mi.rcMonitor.Right - mi.rcMonitor.Left,
                            mi.rcMonitor.Bottom - mi.rcMonitor.Top),
                        mi.szDevice,
                        index++));
                }
                return true;
            },
            IntPtr.Zero);

        return monitors;
    }
}

/// <summary>
/// Helper to create a WinRT Direct3D device for Graphics Capture.
/// </summary>
internal static class Direct3D11Helpers
{
    public static IDirect3DDevice CreateDevice()
    {
        // Use D3D11CreateDevice via P/Invoke or SharpDX equivalent
        // In .NET 8 targeting Windows SDK, we use the built-in projection:
        var d3dDevice = Direct3D11.Direct3D11Interop.CreateDirect3DDeviceFromD3D11Device(
            IntPtr.Zero); // placeholder — real impl creates actual D3D11 device

        return d3dDevice;
    }
}
```

> **Note for implementation:** The CaptureEngine is the most complex component due to WinRT interop. The code above shows the intended structure. During implementation, the exact WinRT API calls must be verified and adjusted. Key concerns:
> - `DisplayArea.FindAllAsync()` — verify exact method name and parameterless call
> - `GraphicsCaptureItem.TryCreateFromDisplayId` — verify availability on Win10 1903+
> - D3D11 device creation — may need `SharpDX.Direct3D11` for proper device creation
> - Surface-to-bitmap copy — needs proper D3D11 staging texture readback
>
> If `TryCreateFromDisplayId` proves unreliable, fallback approach: create a transparent message-only window per monitor, use `GraphicsCaptureItem.TryCreateFromWindowId`.

- [ ] **Step 2: Verify build compiles**

```bash
cd "D:/Projects/ScreenSnap" && dotnet build
```

Note: May need to add `Microsoft.Windows.SDK.NET` NuGet reference for WinRT types. If build fails, add:

```xml
<PackageReference Include="Microsoft.Windows.SDK.NET" Version="10.0.22621.28" />
```

- [ ] **Step 3: Commit**

```bash
git add src/ScreenSnap/CaptureEngine.cs
git commit -m "feat: CaptureEngine with Windows.Graphics.Capture per monitor"
```

---

### Task 9: TrayManager — system tray with context menu

**Files:**
- Create: `src/ScreenSnap/TrayManager.cs`
- Create: `src/ScreenSnap/app.ico`

- [ ] **Step 1: Create a minimal app icon**

Generate `src/ScreenSnap/app.ico`:

```csharp
// Create a simple 32x32 icon via System.Drawing, save as .ico
// Placeholder — actual implementation generates the icon in-memory
// or embeds a minimal valid .ico
```

Alternative: use a simple solid-color icon generated from code. For the plan, create a minimal valid ICO (22 bytes for a single 1x1 pixel icon will work for the tray, or generate a proper one).

Write a helper to create the icon in-code rather than needing an external file:

```bash
# We'll generate app.ico from code during build, or create a minimal one
```

- [ ] **Step 2: Implement TrayManager**

Write `src/ScreenSnap/TrayManager.cs`:

```csharp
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

        // Create or load icon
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
        // Set version 4 for modern balloon support
        nid.uTimeoutOrVersion = 4;
        NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_SETVERSION, ref nid);
    }

    private void ShowContextMenu()
    {
        var menu = NativeMethods.CreatePopupMenu();

        NativeMethods.AppendMenu(menu, NativeMethods.MF_DEFAULT, CMD_OPEN_FOLDER, "Open Screenshot Folder");

        // Recent screenshots submenu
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
                {
                    _onOpenFile(_recentFiles[cmdId - CMD_RECENT_BASE]);
                }
                break;
        }
    }

    private void MessagePump()
    {
        var className = $"ScreenSnap_Tray_{Guid.NewGuid():N}";
        var wcex = new NativeMethods.WNDCLASSEX
        {
            cbSize = Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = WndProc,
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

        // Remove tray icon on exit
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
            var lparam = (int)lParam;
            // Left double-click: open folder
            if (lparam == 0x0203) // WM_LBUTTONDBLCLK
            {
                _onOpenFolder();
                return IntPtr.Zero;
            }
            // Right-click: context menu
            if (lparam == 0x0205) // WM_RBUTTONUP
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
        // Create a simple 16x16 camera-like icon
        var bmp = new Bitmap(16, 16);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);

        // Simple camera body
        using var pen = new Pen(Color.White, 1);
        using var brush = new SolidBrush(Color.FromArgb(200, 200, 200));
        g.FillRectangle(brush, 2, 4, 12, 9);
        g.DrawRectangle(pen, 2, 4, 12, 9);

        // Lens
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
```

- [ ] **Step 3: Verify build**

```bash
cd "D:/Projects/ScreenSnap" && dotnet build
```

Expected: Build succeeds.

- [ ] **Step 4: Commit**

```bash
git add src/ScreenSnap/TrayManager.cs
git commit -m "feat: TrayManager with system tray icon and context menu"
```

---

### Task 10: Program.cs — wire everything together

**Files:**
- Modify: `src/ScreenSnap/Program.cs`

- [ ] **Step 1: Implement Program.cs**

Replace `src/ScreenSnap/Program.cs`:

```csharp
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

    private static async Task Main(string[] args)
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
        if (!TryBecomePrimaryInstance())
        {
            // Another instance is already running
            return;
        }

        // Initialize components
        _fileManager = new FileManager();
        _soundPlayer = new SoundPlayer();
        _autoStart = new AutoStartManager();
        _captureEngine = new CaptureEngine();
        _captureEngine.Initialize();

        // Start pipe server for CLI
        _pipeServer = new PipeServer(
            onScreenshot: path => Task.Run(() => CaptureAndSave(path)),
            onExit: () => _exitSignal.Set());
        _pipeServer.Start();

        // Start system tray
        _tray = new TrayManager(
            onOpenFolder: OpenScreenshotFolder,
            onOpenFile: OpenFile,
            onToggleAutoStart: ToggleAutoStart,
            isAutoStartEnabled: () => _autoStart.Enabled,
            onExit: () => _exitSignal.Set());
        _tray.Initialize();

        // Register F12 hotkey
        _hotkey = new HotkeyManager(() => Task.Run(() => CaptureAndSave(null)));
        var hotkeyOk = _hotkey.Register();
        if (!hotkeyOk)
        {
            _tray.ShowBalloon("ScreenSnap", "F12 is occupied by another program", NativeMethods.NIIF_WARNING);
        }
        else
        {
            _tray.ShowBalloon("ScreenSnap", "Ready — press F12 to capture", NativeMethods.NIIF_INFO);
        }

        // Wait for exit signal
        _exitSignal.Wait();
        Cleanup();
    }

    private static async Task CaptureAndSave(string? customPath)
    {
        try
        {
            var fm = customPath is not null ? new FileManager(customPath) : _fileManager!;
            var monitors = GetMonitors();

            foreach (var monitor in monitors)
            {
                var (path, _) = fm.GetSavePath(monitor.DisplayIndex, monitor.DeviceName);
                var bitmap = await _captureEngine!.CaptureMonitorAsync(monitor);

                if (bitmap is not null)
                {
                    var size = await fm.SavePngAsync(bitmap, path);
                    _tray!.AddRecentFile(path);
                    bitmap.Dispose();
                }
            }

            // Play shutter sound (non-blocking)
            _soundPlayer!.PlayShutter();
        }
        catch (Exception ex)
        {
            _tray?.ShowBalloon("Screenshot Failed", ex.Message, NativeMethods.NIIF_ERROR);
        }
    }

    private static List<MonitorInfo> GetMonitors()
    {
        var monitors = new List<MonitorInfo>();
        int index = 0;

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero, IntPtr.Zero,
            (IntPtr hMonitor, IntPtr hdcMonitor, ref NativeMethods.RECT lprcMonitor, IntPtr dwData) =>
            {
                var mi = new NativeMethods.MONITORINFOEX
                {
                    cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
                };
                if (NativeMethods.GetMonitorInfo(hMonitor, ref mi))
                {
                    monitors.Add(new MonitorInfo(
                        hMonitor,
                        new System.Drawing.Rectangle(
                            mi.rcMonitor.Left, mi.rcMonitor.Top,
                            mi.rcMonitor.Right - mi.rcMonitor.Left,
                            mi.rcMonitor.Bottom - mi.rcMonitor.Top),
                        mi.szDevice,
                        index++));
                }
                return true;
            },
            IntPtr.Zero);

        return monitors;
    }

    private static bool TryBecomePrimaryInstance()
    {
        // Try creating a named mutex
        try
        {
            using var mutex = new Mutex(true, @"Global\ScreenSnap_Primary", out bool createdNew);
            return createdNew;
        }
        catch
        {
            return true;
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
    }
}
```

- [ ] **Step 2: Verify build**

```bash
cd "D:/Projects/ScreenSnap" && dotnet build
```

Expected: Build succeeds. Fix any compilation issues.

- [ ] **Step 3: Commit**

```bash
git add src/ScreenSnap/Program.cs
git commit -m "feat: Program.cs entry point wiring all components"
```

---

### Task 11: install.bat and final integration

**Files:**
- Create: `install.bat`
- Modify: `src/ScreenSnap/ScreenSnap.csproj` (publish config)

- [ ] **Step 1: Add publish profile to csproj**

Append publish config to `src/ScreenSnap/ScreenSnap.csproj` (inside `<PropertyGroup>`):

```xml
<PublishSingleFile>true</PublishSingleFile>
<SelfContained>true</SelfContained>
<IncludeNativeLibrariesForSelfExtract>true</IncludeNativeLibrariesForSelfExtract>
```

- [ ] **Step 2: Create install.bat**

Write `install.bat`:

```batch
@echo off
echo === ScreenSnap Installer ===
echo.

set TARGET=%LocalAppData%\ScreenSnap

echo [1/4] Creating install directory...
if not exist "%TARGET%" mkdir "%TARGET%"

echo [2/4] Copying files...
copy /Y "%~dp0src\ScreenSnap\bin\Release\net8.0-windows10.0.19041.0\win-x64\publish\*" "%TARGET%\" >nul 2>&1

echo [3/4] Creating desktop shortcut...
powershell -Command "$s=(New-Object -COM WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Desktop') + '\ScreenSnap.lnk');$s.TargetPath='%TARGET%\ScreenSnap.exe';$s.Save()"

echo [4/4] Launching ScreenSnap...
start "" "%TARGET%\ScreenSnap.exe"

echo.
echo ScreenSnap installed! Press F12 to capture screenshots.
echo Screenshots saved to: %USERPROFILE%\Pictures\ScreenSnap\
pause
```

- [ ] **Step 3: Publish and smoke test**

```bash
cd "D:/Projects/ScreenSnap" && dotnet publish src/ScreenSnap/ScreenSnap.csproj -c Release
```

Expected: Publish succeeds, single-file exe produced.

Manual verification:
1. Run `src/ScreenSnap/bin/Release/net8.0-windows10.0.19041.0/win-x64/publish/ScreenSnap.exe`
2. Verify system tray icon appears
3. Press F12 — verify screenshot saved to `Pictures\ScreenSnap\`
4. Right-click tray icon — verify menu works
5. Run `ScreenSnap.exe /screenshot` from CLI — verify screenshot taken
6. Run `ScreenSnap.exe /exit` — verify app exits

- [ ] **Step 4: Commit**

```bash
git add install.bat
git commit -m "feat: installer script and publish configuration"
```

---

### Task 12: Comprehensive integration verification

- [ ] **Step 1: Rebuild and run full test suite**

```bash
cd "D:/Projects/ScreenSnap" && dotnet test
```

Expected: all tests pass.

- [ ] **Step 2: Run the app manually and verify the golden path**

Checklist:
1. App starts in system tray
2. F12 captures both monitors (if dual-monitor)
3. PNG files appear in `%USERPROFILE%\Pictures\ScreenSnap\` with correct naming
4. Shutter sound plays
5. Double-click tray icon opens screenshot folder
6. Recent screenshots appear in submenu
7. Auto-start toggle works (check registry)
8. `ScreenSnap.exe /screenshot` triggers capture via CLI
9. `ScreenSnap.exe /exit` exits the app
10. Exit via tray menu works

- [ ] **Step 3: Commit final state**

```bash
git add -A
git commit -m "feat: complete ScreenSnap integration and verification"
```

---

## Dependencies Between Tasks

```
Task 1 (scaffold)
  ├── Task 2 (FileManager) — can parallel with 3, 4
  ├── Task 3 (AutoStartManager) — can parallel with 2, 4
  ├── Task 4 (CommandLine) — can parallel with 2, 3
  ├── Task 5 (SoundPlayer) — depends on Task 1
  ├── Task 6 (PipeServer) — depends on Task 4
  ├── Task 7 (HotkeyManager) — depends on Task 1
  ├── Task 8 (CaptureEngine) — depends on Task 1
  └── Task 9 (TrayManager) — depends on Task 1
Task 10 (Program.cs) — depends on all above
Task 11 (install.bat) — depends on Task 10
Task 12 (integration verify) — depends on Task 11
```

Parallelizable groups:
- Group A: Tasks 2, 3, 4 (all independent TDD tasks)
- Group B: Tasks 5, 7, 8, 9 (independent, no inter-dependencies)
- Group C: Task 6 (depends on Task 4 for Models, but can start after Task 4 is done)
