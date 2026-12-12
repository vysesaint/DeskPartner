using System.IO;
using System.Net.WebSockets;

namespace DeskPartner.Services;

/// <summary>
/// A byte Stream over a ClientWebSocket, so the existing SslStream layer can
/// run unchanged on top of the relay. Binary frames carry opaque bytes; the
/// stream does not care about frame boundaries.
/// </summary>
public sealed class WebSocketStream : Stream
{
    private const int SendChunk = 32 * 1024;

    private readonly ClientWebSocket _ws;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly byte[] _recvBuffer = new byte[32 * 1024];
    private byte[] _pending = Array.Empty<byte>();
    private int _pendingOffset;
    private bool _disposed;

    /// <summary>UTC timestamp of the last frame received, used as a liveness signal.</summary>
    public DateTime LastReceivedUtc { get; private set; } = DateTime.UtcNow;

    public WebSocketStream(ClientWebSocket ws) => _ws = ws;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() { }
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        while (true)
        {
            if (_pendingOffset < _pending.Length)
            {
                int n = Math.Min(buffer.Length, _pending.Length - _pendingOffset);
                _pending.AsMemory(_pendingOffset, n).CopyTo(buffer);
                _pendingOffset += n;
                return n;
            }

            var result = await _ws.ReceiveAsync(_recvBuffer.AsMemory(), cancellationToken);
            LastReceivedUtc = DateTime.UtcNow;
            if (result.MessageType == WebSocketMessageType.Close)
                return 0;
            if (result.MessageType != WebSocketMessageType.Binary)
                continue; // text control frames are not part of the TLS stream

            _pending = _recvBuffer.AsSpan(0, result.Count).ToArray();
            _pendingOffset = 0;
        }
    }

    public override void Write(byte[] buffer, int offset, int count) =>
        WriteAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.Length == 0) return;

        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            int offset = 0;
            while (offset < buffer.Length)
            {
                int n = Math.Min(SendChunk, buffer.Length - offset);
                await _ws.SendAsync(buffer.Slice(offset, n), WebSocketMessageType.Binary,
                    offset + n == buffer.Length, cancellationToken);
                offset += n;
            }
        }
        finally { _sendLock.Release(); }
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            try
            {
                if (_ws.State == WebSocketState.Open)
                {
                    using var cts = new CancellationTokenSource(400);
                    _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", cts.Token)
                       .GetAwaiter().GetResult();
                }
            }
            catch { }
            try { _ws.Dispose(); } catch { }
        }
        base.Dispose(disposing);
    }
}
