using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace DeskPartner.Services;

/// <summary>
/// Desktop Duplication capture for one monitor. The desktop image is copied
/// GPU-side into a staging texture and mapped once per frame, so capture costs
/// a few milliseconds instead of the 20-30 ms GDI screen readback. Diffing and
/// cropping happen on the mapped pixels; only the changed rectangle is encoded.
/// Callers fall back to <see cref="ScreenCapture"/>'s GDI path when the output
/// cannot be duplicated (RDP sessions, rotated outputs, driver refusal).
/// </summary>
internal sealed class DxgiCapture : IDisposable
{
    // ---- HRESULTs / constants -------------------------------------------
    private const int S_OK = 0;
    private const int DXGI_ERROR_INVALID_CALL = unchecked((int)0x887A0001);
    private const int DXGI_ERROR_ACCESS_LOST = unchecked((int)0x887A0026);
    private const int DXGI_ERROR_WAIT_TIMEOUT = unchecked((int)0x887A0027);
    private const int D3D_DRIVER_TYPE_UNKNOWN = 0;
    private const int D3D_DRIVER_TYPE_HARDWARE = 1;
    private const uint D3D11_SDK_VERSION = 7;
    private const uint DXGI_FORMAT_B8G8R8A8_UNORM = 87;
    private const uint D3D11_USAGE_STAGING = 3;
    private const uint D3D11_CPU_ACCESS_READ = 0x20000;
    private const uint D3D11_MAP_READ = 1;
    private const int CURSOR_SHOWING = 0x1;
    private const int DI_NORMAL = 0x0003;
    private const double FullFrameThreshold = 0.45;

    // ---- structures ------------------------------------------------------
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct CURSORINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hCursor;
        public POINT ptScreenPos;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ICONINFO
    {
        public int fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct OUTPUT_DESC
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public RECT DesktopCoordinates;
        public int AttachedToDesktop;
        public int Rotation;
        public IntPtr Monitor;
    }
    [StructLayout(LayoutKind.Sequential)] private struct RATIONAL { public uint Numerator, Denominator; }
    [StructLayout(LayoutKind.Sequential)] private struct MODE_DESC
    {
        public uint Width, Height;
        public RATIONAL RefreshRate;
        public uint Format, ScanlineOrdering, Scaling;
    }
    [StructLayout(LayoutKind.Sequential)] private struct OUTDUPL_DESC
    {
        public MODE_DESC Mode;
        public uint Rotation;
        public int DesktopImageInSystemMemory;
    }
    [StructLayout(LayoutKind.Sequential)] private struct POINTER_POSITION { public int X, Y, Visible; }
    [StructLayout(LayoutKind.Sequential)] private struct FRAME_INFO
    {
        public long LastPresentTime;
        public long LastMouseUpdateTime;
        public uint AccumulatedFrames;
        public int RectsCoalesced;
        public int ProtectedContentMaskedOut;
        public POINTER_POSITION PointerPosition;
        public uint TotalMetadataBufferSize;
        public uint PointerShapeBufferSize;
    }
    [StructLayout(LayoutKind.Sequential)] private struct SAMPLE_DESC { public uint Count; public int Quality; }
    [StructLayout(LayoutKind.Sequential)] private struct TEXTURE2D_DESC
    {
        public uint Width, Height, MipLevels, ArraySize, Format;
        public SAMPLE_DESC Sample;
        public uint Usage, BindFlags, CPUAccessFlags, MiscFlags;
    }
    [StructLayout(LayoutKind.Sequential)] private struct MAPPED_SUBRESOURCE
    {
        public IntPtr Data;
        public uint RowPitch;
        public uint DepthPitch;
    }

    // ---- delegates -------------------------------------------------------
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int QueryInterfaceFn(IntPtr self, ref Guid iid, out IntPtr obj);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ReleaseFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateFactoryFn(ref Guid iid, out IntPtr factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumAdaptersFn(IntPtr self, uint index, out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumOutputsFn(IntPtr self, uint index, out IntPtr output);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int OutputGetDescFn(IntPtr self, out OUTPUT_DESC desc);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int DuplicateOutputFn(IntPtr self, IntPtr device, out IntPtr dupl);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void DuplGetDescFn(IntPtr self, out OUTDUPL_DESC desc);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int AcquireFn(IntPtr self, uint timeout, out FRAME_INFO info, out IntPtr resource);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ReleaseFrameFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateTexture2DFn(IntPtr self, ref TEXTURE2D_DESC desc, IntPtr init, out IntPtr texture);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CopyResourceFn(IntPtr self, IntPtr dst, IntPtr src);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int MapFn(IntPtr self, IntPtr resource, uint sub, uint type, uint flags, out MAPPED_SUBRESOURCE mapped);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void UnmapFn(IntPtr self, IntPtr resource, uint sub);

    [DllImport("d3d11.dll")]
    private static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software,
        uint flags, IntPtr featureLevels, uint numLevels, uint sdkVersion,
        out IntPtr device, out int featureLevel, out IntPtr context);

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(ref Guid iid, out IntPtr factory);

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CURSORINFO pci);
    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr hIcon, ref ICONINFO info);
    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr hIcon,
        int cx, int cy, int istep, IntPtr flickerFree, int flags);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    private static readonly Guid IID_IDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IID_IDXGIOutput1 = new("00cddea8-939b-4b83-a340-a685226666cc");
    private static readonly Guid IID_ID3D11Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");

    private static readonly ImageCodecInfo JpegCodec =
        ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

    // ---- vtable helpers --------------------------------------------------
    private static T Fn<T>(IntPtr obj, int slot) where T : Delegate
    {
        IntPtr vtbl = Marshal.ReadIntPtr(obj);
        IntPtr fn = Marshal.ReadIntPtr(vtbl, slot * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<T>(fn);
    }

    private static void Release(IntPtr obj)
    {
        if (obj != IntPtr.Zero) Fn<ReleaseFn>(obj, 2)(obj);
    }

    private static int QueryInterface(IntPtr obj, ref Guid iid, out IntPtr result)
        => Fn<QueryInterfaceFn>(obj, 0)(obj, ref iid, out result);

    // ---- instance state --------------------------------------------------
    private readonly MonitorInfo _monitor;
    private IntPtr _device, _context, _output1, _dup, _staging;
    private int _w, _h, _stride;
    private int _outW, _outH;
    private double _scale = 1.0;
    private byte[] _prev = Array.Empty<byte>();
    private bool _havePrev;
    private Bitmap? _patch;
    private Graphics? _patchGraphics;
    private int _patchW, _patchH;
    private readonly MemoryStream _buffer = new(256 * 1024);
    private EncoderParameters? _encoder;
    private int _encoderQuality = -1;
    private Rectangle? _lastCursor;
    private IntPtr _hotspotCursor;
    private int _hotspotX, _hotspotY;
    private bool _disposed;
    private bool _dead;

    private AcquireFn? _acquire;
    private ReleaseFrameFn? _releaseFrame;
    private CopyResourceFn? _copyResource;
    private MapFn? _map;
    private UnmapFn? _unmap;

    private DxgiCapture(MonitorInfo monitor) => _monitor = monitor;

    public string Reason { get; private set; } = "";
    public bool Dead => _dead;

    /// <summary>Opens duplication for the monitor whose desktop rectangle matches.</summary>
    public static bool TryCreate(int monitorIndex, MonitorInfo monitor, out DxgiCapture? capture)
    {
        capture = null;
        var cap = new DxgiCapture(monitor);
        try
        {
            if (!cap.Open())
            {
                Diag.Note("dxgi.fail", cap.Reason);
                cap.Dispose();
                return false;
            }
            capture = cap;
            Diag.Note("dxgi.open", $"{monitor.Width}x{monitor.Height} at {monitor.X},{monitor.Y}");
            return true;
        }
        catch (Exception ex)
        {
            cap.Reason = ex.GetType().Name + ": " + ex.Message;
            Diag.Note("dxgi.fail", cap.Reason);
            cap.Dispose();
            return false;
        }
    }

    private bool Open()
    {
        var factoryIid = IID_IDXGIFactory1;
        int hr = CreateDXGIFactory1(ref factoryIid, out var factory);
        if (hr != S_OK || factory == IntPtr.Zero) { Reason = $"factory 0x{hr:X8}"; return false; }

        IntPtr adapter = IntPtr.Zero;
        IntPtr output = IntPtr.Zero;
        try
        {
            var enumAdapters = Fn<EnumAdaptersFn>(factory, 7);
            for (uint a = 0; ; a++)
            {
                hr = enumAdapters(factory, a, out var ad);
                if (hr != S_OK || ad == IntPtr.Zero) break;
                var enumOutputs = Fn<EnumOutputsFn>(ad, 7);
                for (uint o = 0; ; o++)
                {
                    hr = enumOutputs(ad, o, out var op);
                    if (hr != S_OK || op == IntPtr.Zero) break;
                    var getDesc = Fn<OutputGetDescFn>(op, 7);
                    var desc = new OUTPUT_DESC();
                    if (getDesc(op, out desc) == S_OK &&
                        desc.AttachedToDesktop != 0 &&
                        desc.DesktopCoordinates.Left == _monitor.X &&
                        desc.DesktopCoordinates.Top == _monitor.Y &&
                        desc.DesktopCoordinates.Right - desc.DesktopCoordinates.Left == _monitor.Width &&
                        desc.DesktopCoordinates.Bottom - desc.DesktopCoordinates.Top == _monitor.Height)
                    {
                        adapter = ad;
                        output = op;
                        break;
                    }
                    Release(op);
                }
                if (output != IntPtr.Zero) break;
                Release(ad);
            }
            if (output == IntPtr.Zero) { Reason = "no matching output"; return false; }

            // The device must come from the adapter that owns the output.
            // With an explicit adapter the driver type must be UNKNOWN.
            hr = D3D11CreateDevice(adapter, D3D_DRIVER_TYPE_UNKNOWN, IntPtr.Zero, 0,
                IntPtr.Zero, 0, D3D11_SDK_VERSION, out _device, out _, out _context);
            if (hr != S_OK || _device == IntPtr.Zero)
            {
                Reason = $"device 0x{hr:X8}";
                return false;
            }

            var output1Iid = IID_IDXGIOutput1;
            hr = QueryInterface(output, ref output1Iid, out _output1);
            if (hr != S_OK || _output1 == IntPtr.Zero) { Reason = $"output1 0x{hr:X8}"; return false; }

            hr = Fn<DuplicateOutputFn>(_output1, 22)(_output1, _device, out _dup);
            if (hr != S_OK || _dup == IntPtr.Zero) { Reason = $"duplicate 0x{hr:X8}"; return false; }

            var descDupl = new OUTDUPL_DESC();
            Fn<DuplGetDescFn>(_dup, 7)(_dup, out descDupl);
            if (descDupl.Rotation != 1) { Reason = "rotated output"; return false; }
            if (descDupl.Mode.Format != DXGI_FORMAT_B8G8R8A8_UNORM) { Reason = $"format {descDupl.Mode.Format}"; return false; }

            _w = (int)descDupl.Mode.Width;
            _h = (int)descDupl.Mode.Height;
            _stride = _w * 4;
            _prev = new byte[_stride * _h];

            var tex = new TEXTURE2D_DESC
            {
                Width = (uint)_w,
                Height = (uint)_h,
                MipLevels = 1,
                ArraySize = 1,
                Format = DXGI_FORMAT_B8G8R8A8_UNORM,
                Sample = new SAMPLE_DESC { Count = 1 },
                Usage = D3D11_USAGE_STAGING,
                BindFlags = 0,
                CPUAccessFlags = D3D11_CPU_ACCESS_READ,
                MiscFlags = 0
            };
            hr = Fn<CreateTexture2DFn>(_device, 5)(_device, ref tex, IntPtr.Zero, out _staging);
            if (hr != S_OK || _staging == IntPtr.Zero) { Reason = $"staging 0x{hr:X8}"; return false; }

            _acquire = Fn<AcquireFn>(_dup, 8);
            _releaseFrame = Fn<ReleaseFrameFn>(_dup, 14);
            _copyResource = Fn<CopyResourceFn>(_context, 47);
            _map = Fn<MapFn>(_context, 14);
            _unmap = Fn<UnmapFn>(_context, 15);
            return true;
        }
        finally
        {
            Release(output);
            Release(adapter);
            Release(factory);
        }
    }

    /// <summary>
    /// Grabs the latest frame, diffs it at native resolution, and encodes the
    /// changed rectangle scaled to <paramref name="targetWidth"/>. Returns false
    /// only when the duplication is dead and the caller should use GDI.
    /// <paramref name="frame"/>.Changed is false when nothing moved.
    /// </summary>
    public bool TryCapture(int targetWidth, int quality, bool drawCursor, bool forceFull, out CaptureFrame frame)
    {
        frame = new CaptureFrame(null, _outW, _outH, 0, 0, 0, 0, false, false);
        if (_dead || _disposed) return false;

        int hr = _acquire!(_dup, 0, out _, out var resource);
        if (hr == DXGI_ERROR_WAIT_TIMEOUT) return true;
        if (hr != S_OK)
        {
            if (hr == DXGI_ERROR_ACCESS_LOST)
            {
                if (!Reopen()) { _dead = true; return false; }
                return true;
            }
            _dead = true;
            return false;
        }

        try
        {
            var textureIid = IID_ID3D11Texture2D;
            if (QueryInterface(resource, ref textureIid, out var texture) != S_OK)
                return true;
            try
            {
                _copyResource!(_context, _staging, texture);
                hr = _map!(_context, _staging, 0, D3D11_MAP_READ, 0, out var mapped);
                if (hr != S_OK || mapped.Data == IntPtr.Zero) return true;

                try
                {
                    BuildFrame(mapped.Data, (int)mapped.RowPitch, targetWidth, quality, drawCursor, forceFull, out frame);
                }
                finally
                {
                    _unmap!(_context, _staging, 0);
                }
            }
            finally
            {
                Release(texture);
            }
        }
        finally
        {
            _releaseFrame!(_dup);
            Release(resource);
        }
        return true;
    }

    private unsafe void BuildFrame(IntPtr bits, int pitch, int targetWidth, int quality, bool drawCursor, bool forceFull, out CaptureFrame frame)
    {
        int w = _w, h = _h;

        // The desktop is captured at native size and diffed there; only the
        // encoded patch is scaled. Diffing the scaled image would miss changes
        // that vanish at the smaller size.
        double scale = targetWidth > 0 && w > targetWidth ? (double)targetWidth / w : 1.0;
        int ow = Math.Max(4, (int)Math.Round(w * scale)) & ~3;
        int oh = Math.Max(2, (int)Math.Round(h * scale));
        if (ow != _outW || oh != _outH)
        {
            _outW = ow;
            _outH = oh;
            _scale = (double)ow / w;
            forceFull = true;
        }
        double s = _scale;

        Rectangle? cursor = drawCursor ? CursorRect() : null;
        bool cursorMoved = !Nullable.Equals(cursor, _lastCursor);

        bool full = forceFull || !_havePrev;
        int bx = 0, by = 0, bw = w, bh = h;

        if (!full)
        {
            bool pixelChanged = DiffPixels((byte*)bits, pitch, out bx, out by, out bw, out bh);

            if (cursorMoved)
            {
                if (pixelChanged)
                    UnionCursor(ref bx, ref by, ref bw, ref bh, cursor);
                UnionCursor(ref bx, ref by, ref bw, ref bh, _lastCursor);
                if (!pixelChanged)
                {
                    // Nothing in the pixels moved; send the cursor strip alone.
                    bx = int.MaxValue; by = int.MaxValue; bw = bh = 0;
                    UnionCursor(ref bx, ref by, ref bw, ref bh, cursor);
                    UnionCursor(ref bx, ref by, ref bw, ref bh, _lastCursor);
                    pixelChanged = bw > 0 && bh > 0;
                }
            }
            else if (cursor is { } here && pixelChanged)
            {
                UnionCursor(ref bx, ref by, ref bw, ref bh, here);
            }

            if (!pixelChanged)
            {
                frame = new CaptureFrame(null, _outW, _outH, 0, 0, 0, 0, false, false);
                _lastCursor = cursor;
                return;
            }
        }

        if (!full && (long)bw * bh > (long)w * h * FullFrameThreshold)
            full = true;

        if (full)
        {
            bx = 0; by = 0; bw = w; bh = h;
        }

        bx = Math.Clamp(bx, 0, w - 1);
        by = Math.Clamp(by, 0, h - 1);
        bw = Math.Min(bw, w - bx);
        bh = Math.Min(bh, h - by);
        if (bw <= 0 || bh <= 0)
        {
            frame = new CaptureFrame(null, _outW, _outH, 0, 0, 0, 0, false, false);
            _lastCursor = cursor;
            return;
        }

        // Destination rectangle in scaled space. Round outward so the patch
        // covers every source pixel that falls inside the scaled box.
        int px = Math.Clamp((int)Math.Floor(bx * s), 0, _outW - 1);
        int py = Math.Clamp((int)Math.Floor(by * s), 0, _outH - 1);
        int px2 = Math.Clamp((int)Math.Ceiling((bx + bw) * s), px + 1, _outW);
        int py2 = Math.Clamp((int)Math.Ceiling((by + bh) * s), py + 1, _outH);
        int pw = px2 - px, ph = py2 - py;

        // Source rectangle, one pixel wider than the inverse mapping so
        // filtering has real neighbours at the edges.
        int qx = Math.Max(0, (int)Math.Floor(px / s) - 1);
        int qy = Math.Max(0, (int)Math.Floor(py / s) - 1);
        int qx2 = Math.Min(w, (int)Math.Ceiling(px2 / s) + 1);
        int qy2 = Math.Min(h, (int)Math.Ceiling(py2 / s) + 1);

        EnsurePatch(pw, ph);

        using (var src = new Bitmap(w, h, pitch, PixelFormat.Format32bppRgb, bits))
        {
            var g = _patchGraphics!;
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = s >= 1.0 ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(src, new Rectangle(0, 0, pw, ph),
                qx, qy, qx2 - qx, qy2 - qy, GraphicsUnit.Pixel);
        }

        // Baseline is the desktop without the cursor, so a moved cursor erases
        // cleanly and a static cursor is never baked into the diff.
        CopyPrev((byte*)bits, pitch, bx, by, bw, bh);

        if (drawCursor) DrawCursorOnPatch(cursor, px, py, pw, ph);

        if (_encoder == null || _encoderQuality != quality)
        {
            _encoder = new EncoderParameters(1);
            _encoder.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Clamp(quality, 20, 95));
            _encoderQuality = quality;
        }
        _buffer.SetLength(0);
        _patch!.Save(_buffer, JpegCodec, _encoder);
        var jpeg = _buffer.ToArray();

        _havePrev = true;
        _lastCursor = cursor;
        frame = new CaptureFrame(jpeg, _outW, _outH, px, py, pw, ph, full, true);
    }

    private unsafe bool DiffPixels(byte* cur, int pitch, out int bx, out int by, out int bw, out int bh)
    {
        int stride = _stride;
        int h = _h;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;

        fixed (byte* prevBase = _prev)
        {
            for (int y = 0; y < h; y++)
            {
                byte* row = cur + (long)y * pitch;
                byte* prev = prevBase + y * stride;

                int x = 0;
                for (; x + 8 <= stride; x += 8)
                {
                    if (*(ulong*)(row + x) == *(ulong*)(prev + x)) continue;

                    int start = x;
                    while (start > 0 && row[start - 1] != prev[start - 1]) start--;
                    int end = x + 8;
                    while (end < stride && row[end] == prev[end]) end++;
                    while (end > start && row[end - 1] == prev[end - 1]) end--;

                    int px = start / 4, pxEnd = (end + 3) / 4;
                    if (px < minX) minX = px;
                    if (pxEnd > maxX) maxX = pxEnd;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    if (end > x + 8) x = ((end + 7) & ~7) - 8;
                }
                for (; x < stride; x++)
                {
                    if (row[x] == prev[x]) continue;
                    int px = x / 4;
                    if (px < minX) minX = px;
                    if (px + 1 > maxX) maxX = px + 1;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX <= minX || maxY <= minY)
        {
            bx = by = bw = bh = 0;
            return false;
        }

        bx = Math.Max(0, minX - 2);
        by = Math.Max(0, minY - 2);
        bw = Math.Min(_w - bx, maxX - bx + 2);
        bh = Math.Min(_h - by, maxY - by + 2);
        return true;
    }

    private unsafe void CopyPrev(byte* bits, int pitch, int bx, int by, int bw, int bh)
    {
        int bytes = bw * 4;
        unsafe
        {
            fixed (byte* prevBase = _prev)
            {
                for (int y = 0; y < bh; y++)
                    Buffer.MemoryCopy(
                        bits + (long)(by + y) * pitch + bx * 4,
                        prevBase + (by + y) * _stride + bx * 4,
                        bytes, bytes);
            }
        }
    }

    private static void UnionCursor(ref int bx, ref int by, ref int bw, ref int bh, Rectangle? r)
    {
        if (r is not { } c) return;
        if (bw <= 0 || bh <= 0)
        {
            bx = c.Left; by = c.Top; bw = c.Width; bh = c.Height;
            return;
        }
        int x0 = Math.Min(bx, c.Left);
        int y0 = Math.Min(by, c.Top);
        int x1 = Math.Max(bx + bw, c.Right);
        int y1 = Math.Max(by + bh, c.Bottom);
        bx = x0; by = y0; bw = x1 - x0; bh = y1 - y0;
    }

    private Rectangle? CursorRect()
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci) || (ci.flags & CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero)
            return null;
        if (ci.ptScreenPos.X < _monitor.X || ci.ptScreenPos.Y < _monitor.Y ||
            ci.ptScreenPos.X >= _monitor.X + _monitor.Width ||
            ci.ptScreenPos.Y >= _monitor.Y + _monitor.Height)
            return null;

        if (ci.hCursor != _hotspotCursor)
        {
            var ii = new ICONINFO();
            if (!GetIconInfo(ci.hCursor, ref ii)) return null;
            try
            {
                _hotspotCursor = ci.hCursor;
                _hotspotX = ii.xHotspot;
                _hotspotY = ii.yHotspot;
            }
            finally
            {
                if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
                if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
            }
        }

        int dx = ci.ptScreenPos.X - _monitor.X - _hotspotX;
        int dy = ci.ptScreenPos.Y - _monitor.Y - _hotspotY;
        return new Rectangle(dx, dy, 48, 48);
    }

    private void DrawCursorOnPatch(Rectangle? cursor, int px, int py, int pw, int ph)
    {
        if (cursor is not { } c) return;

        double s = _scale;
        int cx = (int)Math.Floor(c.Left * s);
        int cy = (int)Math.Floor(c.Top * s);
        int cw = Math.Max(1, (int)Math.Ceiling(c.Right * s) - cx);
        int ch = Math.Max(1, (int)Math.Ceiling(c.Bottom * s) - cy);

        if (cx + cw <= px || cy + ch <= py || cx >= px + pw || cy >= py + ph) return;

        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci) || (ci.flags & CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero) return;

        IntPtr hdc = _patchGraphics!.GetHdc();
        try
        {
            DrawIconEx(hdc, cx - px, cy - py, ci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
        }
        finally
        {
            _patchGraphics.ReleaseHdc(hdc);
        }
    }

    private void EnsurePatch(int w, int h)
    {
        if (_patch != null && _patchW == w && _patchH == h) return;
        _patchGraphics?.Dispose();
        _patch?.Dispose();
        _patch = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        _patchGraphics = Graphics.FromImage(_patch);
        _patchW = w;
        _patchH = h;
    }

    private bool Reopen()
    {
        try
        {
            if (_dup != IntPtr.Zero) Release(_dup);
            if (_staging != IntPtr.Zero) Release(_staging);
            _dup = IntPtr.Zero;
            _staging = IntPtr.Zero;

            int hr = Fn<DuplicateOutputFn>(_output1, 22)(_output1, _device, out _dup);
            if (hr != S_OK || _dup == IntPtr.Zero) { Reason = $"reduplicate 0x{hr:X8}"; return false; }

            var desc = new OUTDUPL_DESC();
            Fn<DuplGetDescFn>(_dup, 7)(_dup, out desc);
            if ((int)desc.Mode.Width != _w || (int)desc.Mode.Height != _h)
            {
                _w = (int)desc.Mode.Width;
                _h = (int)desc.Mode.Height;
                _stride = _w * 4;
                _prev = new byte[_stride * _h];
                _havePrev = false;
                _outW = _outH = 0;
                _scale = 1.0;
            }

            var tex = new TEXTURE2D_DESC
            {
                Width = (uint)_w,
                Height = (uint)_h,
                MipLevels = 1,
                ArraySize = 1,
                Format = DXGI_FORMAT_B8G8R8A8_UNORM,
                Sample = new SAMPLE_DESC { Count = 1 },
                Usage = D3D11_USAGE_STAGING,
                CPUAccessFlags = D3D11_CPU_ACCESS_READ
            };
            hr = Fn<CreateTexture2DFn>(_device, 5)(_device, ref tex, IntPtr.Zero, out _staging);
            if (hr != S_OK || _staging == IntPtr.Zero) { Reason = $"restaging 0x{hr:X8}"; return false; }

            _acquire = Fn<AcquireFn>(_dup, 8);
            _releaseFrame = Fn<ReleaseFrameFn>(_dup, 14);
            _copyResource = Fn<CopyResourceFn>(_context, 47);
            _map = Fn<MapFn>(_context, 14);
            _unmap = Fn<UnmapFn>(_context, 15);
            Diag.Note("dxgi.reopen", $"{_w}x{_h}");
            return true;
        }
        catch (Exception ex)
        {
            Reason = ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _patchGraphics?.Dispose();
        _patch?.Dispose();
        _patchGraphics = null;
        _patch = null;
        if (_staging != IntPtr.Zero) Release(_staging);
        if (_dup != IntPtr.Zero) Release(_dup);
        if (_output1 != IntPtr.Zero) Release(_output1);
        if (_context != IntPtr.Zero) Release(_context);
        if (_device != IntPtr.Zero) Release(_device);
        _staging = _dup = _output1 = _context = _device = IntPtr.Zero;
    }
}
