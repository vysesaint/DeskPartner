using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace DeskPartner.Services;

public sealed class MonitorInfo
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Primary { get; set; }
    public string Label => $"{(Primary ? "Primary" : "Display " + (Index + 1))} — {Width}×{Height}";
}

/// <summary>
/// One captured frame. <see cref="Full"/> means the JPEG covers the whole
/// image; otherwise it is a patch at (X,Y) inside the W×H image. A frame with
/// <see cref="Changed"/> false means the screen did not move.
/// </summary>
public readonly record struct CaptureFrame(
    byte[]? Jpeg, int W, int H, int X, int Y, int Pw, int Ph, bool Full, bool Changed);

public static class ScreenCapture
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CURSORINFO { public int cbSize; public int flags; public IntPtr hCursor; public POINT ptScreenPos; }
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO { public bool fIcon; public int xHotspot; public int yHotspot; public IntPtr hbmMask; public IntPtr hbmColor; }
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szDevice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX info);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO pci);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr hIcon, ref ICONINFO piconinfo);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr hIcon, int cx, int cy, int istep, IntPtr hbrFlickerFreeDraw, int diFlags);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, uint rop);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);

    private const int CURSOR_SHOWING = 0x1;
    private const int DI_NORMAL = 0x0003;
    private const int MONITORINFOF_PRIMARY = 0x1;
    private const uint SRCCOPY = 0x00CC0020;
    private const int COLORONCOLOR = 3;
    private const int DIB_RGB_COLORS = 0;

    // A patch that covers more than this fraction of the frame is cheaper to
    // send as a whole frame.
    private const double FullFrameThreshold = 0.45;

    private static readonly ImageCodecInfo JpegCodec =
        ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

    private static List<MonitorInfo>? _monitors;
    private static DateTime _monitorsAt = DateTime.MinValue;
    private static readonly object Sync = new();

    private static readonly Dictionary<int, CaptureState> States = new();

    private sealed class CaptureState
    {
        public IntPtr Dc;
        public IntPtr Dib;
        public IntPtr Bits;
        public int W, H, Stride;
        public Bitmap? Wrap;
        public Bitmap? Patch;
        public Graphics? PatchG;
        public byte[] Prev = Array.Empty<byte>();
        public bool HavePrev;
        public EncoderParameters? Encoder;
        public int EncoderQ = -1;
        public readonly MemoryStream Buffer = new(256 * 1024);
    }

    public static List<MonitorInfo> GetMonitors()
    {
        lock (Sync)
        {
            if (_monitors != null && DateTime.UtcNow - _monitorsAt < TimeSpan.FromSeconds(2))
                return _monitors;

            var raw = new List<(RECT rc, string name, bool primary)>();
            MonitorEnumProc proc = (IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data) =>
            {
                var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                if (GetMonitorInfoW(hMonitor, ref mi))
                    raw.Add((mi.rcMonitor, mi.szDevice ?? "", (mi.dwFlags & MONITORINFOF_PRIMARY) != 0));
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero);
            GC.KeepAlive(proc);

            var list = new List<MonitorInfo>();
            for (int i = 0; i < raw.Count; i++)
            {
                var (rc, name, primary) = raw[i];
                list.Add(new MonitorInfo
                {
                    Index = i,
                    Name = name,
                    X = rc.Left,
                    Y = rc.Top,
                    Width = rc.Right - rc.Left,
                    Height = rc.Bottom - rc.Top,
                    Primary = primary
                });
            }
            _monitors = list;
            _monitorsAt = DateTime.UtcNow;
            return list;
        }
    }

    /// <summary>Full JPEG of the monitor, for previews and thumbnails.</summary>
    public static byte[]? CaptureJpeg(int monitorIndex, int maxWidth, int jpegQuality, bool drawCursor, out int outW, out int outH)
    {
        var f = Capture(monitorIndex, maxWidth, jpegQuality, drawCursor, forceFull: true);
        outW = f.W; outH = f.H;
        return f.Jpeg;
    }

    public static CaptureFrame Capture(int monitorIndex, int maxWidth, int jpegQuality, bool drawCursor, bool forceFull)
    {
        lock (Sync)
        {
            var monitors = GetMonitors();
            if (monitors.Count == 0) return new CaptureFrame(null, 0, 0, 0, 0, 0, 0, true, false);
            if (monitorIndex < 0 || monitorIndex >= monitors.Count) monitorIndex = 0;
            var m = monitors[monitorIndex];

            try
            {
                double scale = maxWidth > 0 && m.Width > maxWidth ? (double)maxWidth / m.Width : 1.0;
                int w = Math.Max(4, (int)Math.Round(m.Width * scale)) & ~3;
                int h = Math.Max(2, (int)Math.Round(m.Height * scale));
                bool resized = scale < 1.0;

                var st = GetState(maxWidth);
                EnsureOutput(st, w, h);

                IntPtr screenDc = GetDC(IntPtr.Zero);
                if (screenDc == IntPtr.Zero) return new CaptureFrame(null, w, h, 0, 0, w, h, true, false);
                try
                {
                    if (resized)
                    {
                        SetStretchBltMode(st.Dc, COLORONCOLOR);
                        if (!StretchBlt(st.Dc, 0, 0, w, h, screenDc, m.X, m.Y, m.Width, m.Height, SRCCOPY))
                            return new CaptureFrame(null, w, h, 0, 0, w, h, true, false);
                    }
                    else
                    {
                        if (!BitBlt(st.Dc, 0, 0, w, h, screenDc, m.X, m.Y, SRCCOPY))
                            return new CaptureFrame(null, w, h, 0, 0, w, h, true, false);
                    }
                }
                finally { ReleaseDC(IntPtr.Zero, screenDc); }

                Rectangle? cursorRect = drawCursor ? DrawCursor(st.Dc, m, scale) : null;

                bool full = forceFull || !st.HavePrev || st.Prev.Length != st.Stride * h;

                int bx = 0, by = 0, bw = w, bh = h;
                if (!full && !DiffPixels(st, cursorRect, out bx, out by, out bw, out bh))
                    return new CaptureFrame(null, w, h, 0, 0, 0, 0, full, false);

                if (!full && (double)bw * bh > (double)w * h * FullFrameThreshold)
                {
                    bx = 0; by = 0; bw = w; bh = h;
                    full = true;
                }

                if (st.Encoder == null || st.EncoderQ != jpegQuality)
                {
                    st.Encoder = new EncoderParameters(1);
                    st.Encoder.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Clamp(jpegQuality, 20, 95));
                    st.EncoderQ = jpegQuality;
                }

                byte[] jpeg;
                if (full)
                {
                    st.Buffer.SetLength(0);
                    st.Wrap!.Save(st.Buffer, JpegCodec, st.Encoder);
                    jpeg = st.Buffer.ToArray();
                    CopyPrev(st, 0, 0, w, h);
                }
                else
                {
                    EnsurePatch(st, bw, bh);
                    st.PatchG!.DrawImage(st.Wrap!, new Rectangle(0, 0, bw, bh),
                        new Rectangle(bx, by, bw, bh), GraphicsUnit.Pixel);
                    st.Buffer.SetLength(0);
                    st.Patch!.Save(st.Buffer, JpegCodec, st.Encoder);
                    jpeg = st.Buffer.ToArray();
                    CopyPrev(st, bx, by, bw, bh);
                }

                st.HavePrev = true;
                return new CaptureFrame(jpeg, w, h, bx, by, bw, bh, full, true);
            }
            catch
            {
                return new CaptureFrame(null, 0, 0, 0, 0, 0, 0, true, false);
            }
        }
    }

    private static CaptureState GetState(int maxWidth)
    {
        if (!States.TryGetValue(maxWidth, out var st))
        {
            st = new CaptureState();
            States[maxWidth] = st;
        }
        return st;
    }

    private static void EnsureOutput(CaptureState st, int w, int h)
    {
        if (st.Dib != IntPtr.Zero && st.W == w && st.H == h) return;

        st.PatchG?.Dispose();
        st.Patch?.Dispose();
        st.Patch = null;
        st.PatchG = null;
        st.Wrap?.Dispose();
        st.Wrap = null;
        if (st.Dib != IntPtr.Zero) DeleteObject(st.Dib);
        if (st.Dc != IntPtr.Zero) DeleteDC(st.Dc);
        st.Dib = IntPtr.Zero;
        st.Dc = IntPtr.Zero;
        st.HavePrev = false;

        IntPtr screen = GetDC(IntPtr.Zero);
        try
        {
            st.Dc = CreateCompatibleDC(screen);
            var bih = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h,          // top-down: row 0 is the top of the screen
                biPlanes = 1,
                biBitCount = 24,
                biCompression = 0
            };
            st.Dib = CreateDIBSection(screen, ref bih, DIB_RGB_COLORS, out st.Bits, IntPtr.Zero, 0);
            SelectObject(st.Dc, st.Dib);
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }

        st.W = w; st.H = h;
        st.Stride = (w * 3 + 3) & ~3;
        st.Prev = new byte[st.Stride * h];
        st.Wrap = new Bitmap(w, h, st.Stride, PixelFormat.Format24bppRgb, st.Bits);
    }

    private static void EnsurePatch(CaptureState st, int w, int h)
    {
        if (st.Patch != null && st.Patch.Width == w && st.Patch.Height == h) return;
        st.PatchG?.Dispose();
        st.Patch?.Dispose();
        st.Patch = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        st.PatchG = Graphics.FromImage(st.Patch);
    }

    /// <summary>Copies the given region of the DIB into the baseline buffer.</summary>
    private static void CopyPrev(CaptureState st, int bx, int by, int bw, int bh)
    {
        int stride = st.Stride;
        int bytes = bw * 3;
        unsafe
        {
            byte* src = (byte*)st.Bits;
            fixed (byte* dst = st.Prev)
            {
                for (int y = by; y < by + bh; y++)
                    Buffer.MemoryCopy(src + y * stride + bx * 3, dst + y * stride + bx * 3, bytes, bytes);
            }
        }
    }

    /// <summary>
    /// Row-major 24-bit diff against the previous baseline. Returns false when
    /// nothing changed. <paramref name="cursor"/> is unioned in so a moved
    /// cursor is always transmitted.
    /// </summary>
    private static unsafe bool DiffPixels(CaptureState st, Rectangle? cursor,
        out int bx, out int by, out int bw, out int bh)
    {
        int stride = st.Stride;
        int h = st.H;
        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;

        byte* cur = (byte*)st.Bits;
        fixed (byte* prevBase = st.Prev)
        {
            for (int y = 0; y < h; y++)
            {
                byte* row = cur + y * stride;
                byte* prevRow = prevBase + y * stride;

                int x = 0;
                for (; x + 8 <= stride; x += 8)
                {
                    if (*(ulong*)(row + x) == *(ulong*)(prevRow + x)) continue;

                    int start = x;
                    while (start > 0 && row[start - 1] != prevRow[start - 1]) start--;
                    int end = x + 8;
                    while (end < stride && row[end] == prevRow[end]) end++;
                    while (end > start && row[end - 1] == prevRow[end - 1]) end--;

                    int px = start / 3, pxEnd = (end + 2) / 3;
                    if (px < minX) minX = px;
                    if (pxEnd > maxX) maxX = pxEnd;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    if (end > x + 8) x = ((end + 7) & ~7) - 8;
                }
                for (; x < stride; x++)
                {
                    if (row[x] == prevRow[x]) continue;
                    int px = x / 3;
                    if (px < minX) minX = px;
                    if (px + 1 > maxX) maxX = px + 1;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (cursor is { } cr)
        {
            int cx0 = Math.Max(0, cr.Left), cy0 = Math.Max(0, cr.Top);
            int cx1 = Math.Min(st.W, cr.Right), cy1 = Math.Min(h, cr.Bottom);
            if (cx1 > cx0 && cy1 > cy0)
            {
                if (cx0 < minX) minX = cx0;
                if (cx1 > maxX) maxX = cx1;
                if (cy0 < minY) minY = cy0;
                if (cy1 > maxY) maxY = cy1;
            }
        }

        if (maxX <= minX || maxY <= minY)
        {
            bx = by = bw = bh = 0;
            return false;
        }

        bx = Math.Max(0, minX - 2);
        by = Math.Max(0, minY - 2);
        bw = Math.Min(st.W - bx, maxX - bx + 2);
        bh = Math.Min(h - by, maxY - by + 2);
        return true;
    }

    private static Rectangle? DrawCursor(IntPtr dc, MonitorInfo m, double scale)
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci) || ci.flags != CURSOR_SHOWING || ci.hCursor == IntPtr.Zero) return null;
        if (ci.ptScreenPos.X < m.X || ci.ptScreenPos.Y < m.Y ||
            ci.ptScreenPos.X >= m.X + m.Width || ci.ptScreenPos.Y >= m.Y + m.Height) return null;

        var ii = new ICONINFO();
        if (!GetIconInfo(ci.hCursor, ref ii)) return null;
        try
        {
            int x = (int)Math.Round((ci.ptScreenPos.X - m.X) * scale);
            int y = (int)Math.Round((ci.ptScreenPos.Y - m.Y) * scale);
            int dx = x - ii.xHotspot;
            int dy = y - ii.yHotspot;

            DrawIconEx(dc, dx, dy, ci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);

            // 48x48 covers the standard cursor plus its shadow; the diff box
            // gets a couple of pixels of padding on top.
            return new Rectangle(dx, dy, 48, 48);
        }
        finally
        {
            if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
        }
    }
}
