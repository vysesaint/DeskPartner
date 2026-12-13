using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace DeskPartner.Protocol;

public static class MsgType
{
    public const byte Hello = 1;
    public const byte HelloAck = 2;
    public const byte Auth = 3;
    public const byte AuthResult = 4;
    public const byte SessionInfo = 5;
    public const byte Frame = 0x10;
    public const byte Monitors = 0x11;
    public const byte SelectMonitor = 0x12;
    public const byte Quality = 0x13;
    public const byte RequestKey = 0x14;
    public const byte Patch = 0x15;
    public const byte Media = 0x16;
    public const byte Mouse = 0x20;
    public const byte Key = 0x21;
    public const byte Wheel = 0x22;
    public const byte Clipboard = 0x30;
    public const byte FileListReq = 0x40;
    public const byte FileListRes = 0x41;
    public const byte FileGetReq = 0x42;
    public const byte FileGetRes = 0x43;
    public const byte FilePutReq = 0x44;
    public const byte FilePutRes = 0x45;
    public const byte FileChunk = 0x46;
    public const byte FileEnd = 0x47;
    public const byte FileErr = 0x48;
    public const byte Ping = 0x50;
    public const byte Pong = 0x51;
    public const byte Disconnect = 0x60;
    public const byte Control = 0x61;
}

public readonly struct Packet
{
    public byte Type { get; }
    public byte[] Payload { get; }
    public Packet(byte type, byte[] payload) { Type = type; Payload = payload; }
}

public static class Frames
{
    public const int MaxPayload = 32 * 1024 * 1024;

    public static async Task SendAsync(Stream s, byte type, byte[] payload, CancellationToken ct = default)
    {
        var head = new byte[5];
        BinaryPrimitives.WriteInt32BigEndian(head, payload.Length);
        head[4] = type;
        await s.WriteAsync(head.AsMemory(0, 5), ct).ConfigureAwait(false);
        if (payload.Length > 0)
            await s.WriteAsync(payload, ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<Packet> ReadAsync(Stream s, CancellationToken ct = default)
    {
        var head = new byte[5];
        await ReadExactAsync(s, head, ct).ConfigureAwait(false);
        int len = BinaryPrimitives.ReadInt32BigEndian(head);
        if (len < 0 || len > MaxPayload)
            throw new InvalidDataException("frame length out of range: " + len);
        var payload = new byte[len];
        if (len > 0) await ReadExactAsync(s, payload, ct).ConfigureAwait(false);
        return new Packet(head[4], payload);
    }

    public static async Task ReadExactAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        int off = 0;
        while (off < buf.Length)
        {
            int n = await s.ReadAsync(buf.AsMemory(off, buf.Length - off), ct).ConfigureAwait(false);
            if (n <= 0) throw new EndOfStreamException("connection closed");
            off += n;
        }
    }

    public static byte[] Text(string s) => Encoding.UTF8.GetBytes(s);
    public static string ReadText(byte[] b) => Encoding.UTF8.GetString(b);
}

public static class Buf
{
    public static byte[] Rgb(byte[] a) => a;

    public static BinaryWriter Writer(MemoryStream ms) => new(ms, Encoding.UTF8, true);

    public static byte[] Build(Action<BinaryWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true)) write(w);
        return ms.ToArray();
    }

    public static string Str(this BinaryReader r) => r.ReadString();
}
