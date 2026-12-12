using System.Drawing;
using System.IO;
using System.Drawing.Imaging;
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

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref RECT rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEX info);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO pci);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr hIcon, ref ICONINFO piconinfo);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr hIcon, int cx, int cy, int istep, IntPtr hbrFlickerFreeDraw, int diFlags);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);

    private const int CURSOR_SHOWING = 0x1;
    private const int DI_NORMAL = 0x0003;
    private const int MONITORINFOF_PRIMARY = 0x1;

    private static readonly ImageCodecInfo JpegCodec =
        ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

    public static List<MonitorInfo> GetMonitors()
    {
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
        return list;
    }

    public static byte[]? CaptureJpeg(int monitorIndex, int maxWidth, int jpegQuality, bool drawCursor, out int outW, out int outH)
    {
        outW = 0; outH = 0;
        var monitors = GetMonitors();
        if (monitors.Count == 0) return null;
        if (monitorIndex < 0 || monitorIndex >= monitors.Count) monitorIndex = 0;
        var m = monitors[monitorIndex];
        var b = new Rectangle(m.X, m.Y, m.Width, m.Height);

        try
        {
            using var full = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(full))
            {
                g.CopyFromScreen(b.Left, b.Top, 0, 0, b.Size, CopyPixelOperation.SourceCopy);
                if (drawCursor) DrawCursor(g, b);
            }

            double scale = maxWidth > 0 && b.Width > maxWidth ? (double)maxWidth / b.Width : 1.0;
            int w = Math.Max(2, (int)Math.Round(b.Width * scale));
            int h = Math.Max(2, (int)Math.Round(b.Height * scale));
            Bitmap output = full;
            Bitmap? resized = null;
            if (scale < 1.0)
            {
                resized = new Bitmap(w, h, PixelFormat.Format24bppRgb);
                using (var g2 = Graphics.FromImage(resized))
                {
                    g2.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                    g2.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighSpeed;
                    g2.DrawImage(full, new Rectangle(0, 0, w, h));
                }
                output = resized;
            }

            using var ms = new MemoryStream();
            using var p = new EncoderParameters(1);
            p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)Math.Clamp(jpegQuality, 20, 95));
            output.Save(ms, JpegCodec, p);
            outW = output.Width; outH = output.Height;
            resized?.Dispose();
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    private static void DrawCursor(Graphics g, Rectangle screenBounds)
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        if (!GetCursorInfo(ref ci) || ci.flags != CURSOR_SHOWING || ci.hCursor == IntPtr.Zero) return;
        if (!screenBounds.Contains(ci.ptScreenPos.X, ci.ptScreenPos.Y)) return;

        var ii = new ICONINFO();
        if (!GetIconInfo(ci.hCursor, ref ii)) return;
        try
        {
            IntPtr hdc = g.GetHdc();
            try
            {
                DrawIconEx(hdc, ci.ptScreenPos.X - screenBounds.X - ii.xHotspot,
                    ci.ptScreenPos.Y - screenBounds.Y - ii.yHotspot,
                    ci.hCursor, 0, 0, 0, IntPtr.Zero, DI_NORMAL);
            }
            finally { g.ReleaseHdc(hdc); }
        }
        finally
        {
            if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
            if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
        }
    }
}
