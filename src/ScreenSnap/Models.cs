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
