using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

namespace ScreenSnap;

/// <summary>
/// Captures screenshots from individual monitors using the Windows.Graphics.Capture API.
/// Uses the IGraphicsCaptureItemInterop COM interface to create capture items directly
/// from HMONITOR handles (no helper window needed).  The Direct3D11 device is created
/// via raw P/Invoke and wrapped into a WinRT IDirect3DDevice.
/// </summary>
public class CaptureEngine
{
    // ──────────────────────────────────────────────
    //  COM / WinRT IIDs
    // ──────────────────────────────────────────────

    // IGraphicsCaptureItemInterop
    // {3628E81B-3C43-4D3C-9F9C-8BEE77F1FE0E}
    private static readonly Guid IID_IGraphicsCaptureItemInterop =
        new(0x3628E81B, 0x3C43, 0x4D3C, 0x9F, 0x9C, 0x8B, 0xEE, 0x77, 0xF1, 0xFE, 0x0E);

    // IGraphicsCaptureItem
    // {79C3F95B-31F7-4B76-9ED1-10FDEA2DA79B}
    private static readonly Guid IID_IGraphicsCaptureItem =
        new(0x79C3F95B, 0x31F7, 0x4B76, 0x9E, 0xD1, 0x10, 0xFD, 0xEA, 0x2D, 0xA7, 0x9B);

    // IDXGIDevice
    // {54EC77FA-1377-44E6-8C32-88FD5F44C84C}
    private static readonly Guid IID_IDXGIDevice =
        new(0x54EC77FA, 0x1377, 0x44E6, 0x8C, 0x32, 0x88, 0xFD, 0x5F, 0x44, 0xC8, 0x4C);

    // ──────────────────────────────────────────────
    //  COM interop interface definitions
    // ──────────────────────────────────────────────

    /// <summary>
    /// COM interop interface that allows creating GraphicsCaptureItem
    /// instances from Win32 HWND or HMONITOR handles.
    /// </summary>
    [ComImport]
    [Guid("3628E81B-3C43-4D3C-9F9C-8BEE77F1FE0E")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        [PreserveSig]
        int CreateForWindow(
            IntPtr hwnd,
            [In] ref Guid riid,
            out IntPtr result);

        [PreserveSig]
        int CreateForMonitor(
            IntPtr hMonitor,
            [In] ref Guid riid,
            out IntPtr result);
    }

    // ──────────────────────────────────────────────
    //  Native method declarations
    // ──────────────────────────────────────────────

    // COM IUnknown vtable helpers

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int QueryInterfaceDelegate(IntPtr pThis, ref Guid riid, out IntPtr ppvObject);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ReleaseDelegate(IntPtr pThis);

    // D3D11 native

    private const uint D3D11_SDK_VERSION = 7;
    private const int D3D_DRIVER_TYPE_HARDWARE = 1;
    private const uint D3D11_CREATE_DEVICE_BGRA_SUPPORT = 0x20;

    [DllImport("d3d11.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int D3D11CreateDevice(
        IntPtr pAdapter,
        int DriverType,
        IntPtr Software,
        uint Flags,
        IntPtr pFeatureLevels,
        uint FeatureLevels,
        uint SDKVersion,
        out IntPtr ppDevice,
        out int pFeatureLevel,
        out IntPtr ppImmediateContext);

    // CreateDirect3D11DeviceFromDXGIDevice – exported by d3d11.dll on
    // Windows 10 2004+.  Wraps a native IDXGIDevice inside a WinRT
    // IDirect3DDevice suitable for the GraphicsCapture pipeline.
    [DllImport("d3d11.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(
        IntPtr dxgiDevice,
        out IntPtr pDirect3DDevice);

    // WinRT activation

    [DllImport("combase.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int RoGetActivationFactory(
        [MarshalAs(UnmanagedType.HString)] string activatableClassId,
        [In] ref Guid iid,
        out IntPtr factory);

    // ──────────────────────────────────────────────
    //  State
    // ──────────────────────────────────────────────

    private IDirect3DDevice? _d3dDevice;

    // ──────────────────────────────────────────────
    //  Public API
    // ──────────────────────────────────────────────

    /// <summary>
    /// Initializes the Direct3D11 device required for the capture pipeline.
    /// Must be called once before any capture operations.
    /// </summary>
    public void Initialize()
    {
        _d3dDevice = CreateDirect3DDevice();
    }

    /// <summary>
    /// Enumerates all active display monitors using EnumDisplayMonitors.
    /// </summary>
    public IReadOnlyList<MonitorInfo> EnumerateMonitors()
    {
        var monitors = new List<MonitorInfo>();
        var displayIndex = -1;

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr hMonitor, IntPtr hdcMonitor, ref NativeMethods.RECT lprcMonitor, IntPtr dwData) =>
            {
                displayIndex++;

                var mi = new NativeMethods.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>()
                };

                if (NativeMethods.GetMonitorInfo(hMonitor, ref mi))
                {
                    var bounds = new Rectangle(
                        mi.rcMonitor.Left,
                        mi.rcMonitor.Top,
                        mi.rcMonitor.Right - mi.rcMonitor.Left,
                        mi.rcMonitor.Bottom - mi.rcMonitor.Top);

                    monitors.Add(new MonitorInfo(
                        hMonitor,
                        bounds,
                        mi.szDevice,
                        displayIndex));
                }

                return true;
            },
            IntPtr.Zero);

        return monitors;
    }

    /// <summary>
    /// Captures a screenshot from the specified monitor using
    /// IGraphicsCaptureItemInterop.CreateForMonitor.
    /// </summary>
    public async Task<Bitmap?> CaptureMonitorAsync(MonitorInfo monitor)
    {
        if (_d3dDevice is null)
            throw new InvalidOperationException(
                "CaptureEngine not initialized. Call Initialize() first.");

        var item = CreateCaptureItemForMonitor(monitor);
        if (item is null)
            return null;

        try
        {
            using var framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                _d3dDevice,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                2,
                item.Size);

            using var session = framePool.CreateCaptureSession(item);
            var tcs = new TaskCompletionSource<Bitmap?>();

            framePool.FrameArrived += (pool, _) =>
            {
                try
                {
                    using var frame = pool.TryGetNextFrame();
                    if (frame is null) return;

                    var bitmap = CopyFrameToBitmap(frame);
                    if (bitmap is not null)
                        tcs.TrySetResult(bitmap);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            };

            session.StartCapture();

            // Wait up to 3 seconds for a frame to arrive
            var timeout = Task.Delay(3000);
            var completed = await Task.WhenAny(tcs.Task, timeout);

            // Dispose (stop) the session – the using block will call Dispose
            // but we call it explicitly so we can reason about ordering vs. the
            // TCS completion.
            session.Dispose();

            if (completed == tcs.Task)
                return await tcs.Task;

            return null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Captures screenshots from all monitors in parallel.
    /// </summary>
    public async Task<IReadOnlyList<Bitmap?>> CaptureAllMonitorsAsync()
    {
        var monitors = EnumerateMonitors();
        var tasks = monitors.Select(m => CaptureMonitorAsync(m));
        var results = await Task.WhenAll(tasks);
        return results;
    }

    // ──────────────────────────────────────────────
    //  Private: capture item creation
    // ──────────────────────────────────────────────

    /// <summary>
    /// Creates a GraphicsCaptureItem for the target monitor via the
    /// IGraphicsCaptureItemInterop COM interface.  This calls
    /// CreateForMonitor with the HMONITOR from the MonitorInfo record,
    /// eliminating the need for a helper window.
    /// </summary>
    private static GraphicsCaptureItem? CreateCaptureItemForMonitor(MonitorInfo monitor)
    {
        // Obtain the IGraphicsCaptureItemInterop factory from the
        // GraphicsCaptureItem activation factory.
        var interop = GetActivationFactory<IGraphicsCaptureItemInterop>(
            "Windows.Graphics.Capture.GraphicsCaptureItem",
            IID_IGraphicsCaptureItemInterop);

        if (interop is null)
            return null;

        try
        {
            // Local copy required because static readonly fields
            // cannot be passed as 'ref' arguments.
            var riid = IID_IGraphicsCaptureItem;

            int hr = interop.CreateForMonitor(
                monitor.HMonitor,
                ref riid,
                out IntPtr pItem);

            if (hr < 0)
                return null;

            try
            {
                // Wrap the native IGraphicsCaptureItem* in a managed
                // GraphicsCaptureItem via the CsWinRT FromAbi factory.
                return GraphicsCaptureItem.FromAbi(pItem);
            }
            finally
            {
                // The managed wrapper (if created) now owns a reference;
                // release our COM reference regardless.
                Marshal.Release(pItem);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            // Release the COM factory reference obtained by
            // GetActivationFactory.
            Marshal.ReleaseComObject(interop);
        }
    }

    // ──────────────────────────────────────────────
    //  Private: frame to Bitmap conversion
    // ──────────────────────────────────────────────

    /// <summary>
    /// Copies pixel data from a captured Direct3D11 frame into a
    /// System.Drawing.Bitmap suitable for saving as PNG.
    /// </summary>
    private static Bitmap? CopyFrameToBitmap(Direct3D11CaptureFrame frame)
    {
        try
        {
            using var surface = frame.Surface;

            // SoftwareBitmap.CreateCopyFromSurfaceAsync reads back the D3D
            // surface into CPU-accessible memory in Bgra8 pixel format.
            using var softwareBitmap = SoftwareBitmap
                .CreateCopyFromSurfaceAsync(surface)
                .GetAwaiter()
                .GetResult();

            int width = softwareBitmap.PixelWidth;
            int height = softwareBitmap.PixelHeight;

            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            var rect = new Rectangle(0, 0, width, height);
            var bmpData = bitmap.LockBits(rect, ImageLockMode.WriteOnly, bitmap.PixelFormat);

            try
            {
                // SoftwareBitmap Bgra8 byte layout is [B,G,R,A] which matches
                // GDI+ Format32bppArgb in little-endian memory order.
                int byteCount = width * height * 4;
                var buffer = new Windows.Storage.Streams.Buffer((uint)byteCount);
                softwareBitmap.CopyToBuffer(buffer);

                Marshal.Copy(buffer.ToArray(), 0, bmpData.Scan0, byteCount);
            }
            finally
            {
                bitmap.UnlockBits(bmpData);
            }

            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    // ──────────────────────────────────────────────
    //  Private: Direct3D11 device creation
    // ──────────────────────────────────────────────

    /// <summary>
    /// Creates a hardware Direct3D11 device with BGRA support and wraps it
    /// into a WinRT IDirect3DDevice via the CreateDirect3D11DeviceFromDXGIDevice
    /// system API.
    /// </summary>
    private static IDirect3DDevice CreateDirect3DDevice()
    {
        // Feature levels in descending order of preference.
        //   11_1 = 0xB100   10_1 = 0xA100   9_3 = 0x9300
        //   11_0 = 0xB000   10_0 = 0xA000   9_2 = 0x9200   9_1 = 0x9100
        var featureLevels = new int[]
        {
            0xB100, 0xB000, 0xA100, 0xA000, 0x9300, 0x9200, 0x9100
        };

        var handle = GCHandle.Alloc(featureLevels, GCHandleType.Pinned);
        try
        {
            int hr = D3D11CreateDevice(
                pAdapter: IntPtr.Zero,
                DriverType: D3D_DRIVER_TYPE_HARDWARE,
                Software: IntPtr.Zero,
                Flags: D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                pFeatureLevels: handle.AddrOfPinnedObject(),
                FeatureLevels: (uint)featureLevels.Length,
                SDKVersion: D3D11_SDK_VERSION,
                ppDevice: out IntPtr pD3D11Device,
                pFeatureLevel: out int _,
                ppImmediateContext: out IntPtr pImmediateContext);

            if (hr < 0)
                throw new InvalidOperationException(
                    $"D3D11CreateDevice failed. HRESULT: 0x{hr:X8}");

            try
            {
                // Query IDXGIDevice from the native ID3D11Device.
                IntPtr pDxgiDevice = ComQueryInterface(
                    pD3D11Device, IID_IDXGIDevice);

                try
                {
                    // Wrap the DXGI device into a WinRT IDirect3DDevice.
                    hr = CreateDirect3D11DeviceFromDXGIDevice(
                        pDxgiDevice, out IntPtr pWinRTDevice);

                    if (hr < 0)
                        throw new InvalidOperationException(
                            $"CreateDirect3D11DeviceFromDXGIDevice failed. HRESULT: 0x{hr:X8}");

                    // The native function returns an IInspectable* that implements
                    // IDirect3DDevice.  Wrap it via Marshal.GetObjectForIUnknown so
                    // the CLR creates a proper RCW for the WinRT interface.
                    object rcw = Marshal.GetObjectForIUnknown(pWinRTDevice);

                    // Release our native reference; the RCW now owns one.
                    Marshal.Release(pWinRTDevice);

                    return (IDirect3DDevice)rcw;
                }
                finally
                {
                    ComRelease(pDxgiDevice);
                }
            }
            finally
            {
                ComRelease(pD3D11Device);
                ComRelease(pImmediateContext);
            }
        }
        finally
        {
            handle.Free();
        }
    }

    // ──────────────────────────────────────────────
    //  Private: WinRT activation factory helper
    // ──────────────────────────────────────────────

    /// <summary>
    /// Retrieves an activation-factory COM interface for the given WinRT
    /// runtime class and returns it as the requested interface T.
    /// </summary>
    private static T? GetActivationFactory<T>(string className, Guid iid)
        where T : class
    {
        int hr = RoGetActivationFactory(className, ref iid, out IntPtr factoryPtr);
        if (hr < 0)
            return null;

        object obj = Marshal.GetObjectForIUnknown(factoryPtr);
        Marshal.Release(factoryPtr);
        return obj as T;
    }

    // ──────────────────────────────────────────────
    //  Private: raw COM utilities
    // ──────────────────────────────────────────────

    /// <summary>
    /// Calls IUnknown::QueryInterface on a raw COM pointer.
    /// </summary>
    private static IntPtr ComQueryInterface(IntPtr pUnk, Guid riid)
    {
        IntPtr vtable = Marshal.ReadIntPtr(pUnk);
        IntPtr qiPtr = Marshal.ReadIntPtr(vtable);
        var qi = Marshal.GetDelegateForFunctionPointer<QueryInterfaceDelegate>(qiPtr);
        int hr = qi(pUnk, ref riid, out IntPtr ppv);
        Marshal.ThrowExceptionForHR(hr);
        return ppv;
    }

    /// <summary>
    /// Calls IUnknown::Release on a raw COM pointer.
    /// </summary>
    private static void ComRelease(IntPtr pUnk)
    {
        IntPtr vtable = Marshal.ReadIntPtr(pUnk);
        // Release is the third vtable entry (index 2).
        IntPtr releasePtr = Marshal.ReadIntPtr(vtable, 2 * IntPtr.Size);
        var release = Marshal.GetDelegateForFunctionPointer<ReleaseDelegate>(releasePtr);
        release(pUnk);
    }
}
