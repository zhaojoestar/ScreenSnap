using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ScreenSnap;

public class CaptureEngine
{
    private bool _initialized;

    public void Initialize()
    {
        _initialized = true;
    }

    public IReadOnlyList<MonitorInfo> EnumerateMonitors()
    {
        var monitors = new List<MonitorInfo>();
        int index = 0;

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero, IntPtr.Zero,
            (IntPtr hMonitor, IntPtr hdcMonitor, ref NativeMethods.RECT lprcMonitor, IntPtr dwData) =>
            {
                var mi = new NativeMethods.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
                };
                if (NativeMethods.GetMonitorInfo(hMonitor, ref mi))
                {
                    monitors.Add(new MonitorInfo(
                        hMonitor,
                        new Rectangle(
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

    public Task<Bitmap?> CaptureMonitorAsync(MonitorInfo monitor)
    {
        return Task.Run(() =>
        {
            try
            {
                var bounds = monitor.Bounds;
                var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
                using var g = Graphics.FromImage(bitmap);
                g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size,
                    CopyPixelOperation.SourceCopy);
                return (Bitmap?)bitmap;
            }
            catch
            {
                return null;
            }
        });
    }
}
