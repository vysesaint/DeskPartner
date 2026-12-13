namespace DeskPartner.Services;

/// <summary>
/// Capture front end for one session. Prefers DXGI Desktop Duplication and
/// falls back to the GDI screen read the moment duplication refuses or dies
/// (RDP, rotated output, driver reset). A failed DXGI open is retried every
/// minute, so a driver recovery mid-session is picked up without a restart.
/// The backend change forces a fresh full frame, because the two backends keep
/// separate diff baselines.
/// </summary>
internal sealed class CapturePipeline : IDisposable
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(60);

    private readonly object _sync = new();
    private int _monitor = -1;
    private int _width = -1;
    private DxgiCapture? _dxgi;
    private DateTime _retryAt = DateTime.MinValue;
    private bool _needFull = true;
    private bool _disposed;

    /// <summary>"dxgi" or "gdi"; for diagnostics only.</summary>
    public string Backend => _dxgi is { Dead: false } ? "dxgi" : "gdi";

    public CaptureFrame Capture(int monitor, int maxWidth, int quality, bool drawCursor, bool forceFull)
    {
        lock (_sync)
        {
            if (_disposed) return ScreenCapture.Capture(monitor, maxWidth, quality, drawCursor, true);
            Ensure(monitor, maxWidth);

            if (_dxgi != null)
            {
                try
                {
                    if (_dxgi.TryCapture(maxWidth, quality, drawCursor, forceFull || _needFull, out var frame))
                    {
                        _needFull = false;
                        return frame;
                    }
                }
                catch (Exception ex)
                {
                    AuditLog.Write("capture.dxgi", ex.GetType().Name + ": " + ex.Message);
                }

                Diag.Note("dxgi.dead", _dxgi.Reason);
                _dxgi.Dispose();
                _dxgi = null;
                _retryAt = DateTime.UtcNow + RetryDelay;
                _needFull = true;
                forceFull = true;
            }

            var gdi = ScreenCapture.Capture(monitor, maxWidth, quality, drawCursor, forceFull || _needFull);
            _needFull = false;
            return gdi;
        }
    }

    private void Ensure(int monitor, int maxWidth)
    {
        if (monitor == _monitor && maxWidth == _width)
        {
            if (_dxgi == null && DateTime.UtcNow >= _retryAt)
                Open(monitor);
            return;
        }

        _monitor = monitor;
        _width = maxWidth;
        _dxgi?.Dispose();
        _dxgi = null;
        _needFull = true;
        Open(monitor);
    }

    private void Open(int monitor)
    {
        var monitors = ScreenCapture.GetMonitors();
        if (monitor < 0 || monitor >= monitors.Count)
        {
            _retryAt = DateTime.UtcNow + RetryDelay;
            return;
        }

        if (DxgiCapture.TryCreate(monitor, monitors[monitor], out var capture) && capture != null)
        {
            _dxgi = capture;
            _retryAt = DateTime.MinValue;
        }
        else
        {
            _retryAt = DateTime.UtcNow + RetryDelay;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _dxgi?.Dispose();
            _dxgi = null;
        }
    }
}
