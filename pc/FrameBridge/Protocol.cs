using System.Buffers.Binary;
using System.Text;

namespace FrameBridge;

// FrameBridge wire protocol v2 (docs/protocol.md, protocol/framebridge_protocol.h).
static class Protocol
{
    public const string Hello = "FRAMEBRIDGE 2\n";
    public const int HeaderSize = 5;
    public const int MaxPayload = 1024 * 1024 + 64;
    public const int MaxClipboardBytes = 1024 * 1024;
    public const int HeartbeatMs = 500;
    public const int TimeoutMs = 2500;

    public const byte Key = 1;
    public const byte Heartbeat = 2;
    public const byte ReleaseAll = 3;
    public const byte MouseMove = 4;
    public const byte MouseWheel = 5;
    public const byte MouseButton = 6;
    public const byte Clipboard = 10;
    public const byte Settings = 12;
    public const byte Banner = 13;
    public const byte Screenshot = 14;
    public const byte BatteryBanner = 15;
    public const byte Sleep = 16;
    public const byte Panel = 20;
    public const byte Headset = 21;
    public const byte Picture = 22;
    public const byte Battery = 23;
    public const int MaxPictureBytes = 64 * 1024 * 1024;
    public const byte Status = 30;

    public static byte[] Frame(byte type, ReadOnlySpan<byte> payload)
    {
        var frame = new byte[HeaderSize + payload.Length];
        frame[0] = type;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(1), (uint)payload.Length);
        payload.CopyTo(frame.AsSpan(HeaderSize));
        return frame;
    }

    public static byte[] KeyFrame(ushort evdevCode, bool down)
    {
        Span<byte> payload = stackalloc byte[3];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, evdevCode);
        payload[2] = down ? (byte)1 : (byte)0;
        return Frame(Key, payload);
    }

    public static byte[] PairFrame(byte type, short first, short second)
    {
        Span<byte> payload = stackalloc byte[4];
        BinaryPrimitives.WriteInt16LittleEndian(payload, first);
        BinaryPrimitives.WriteInt16LittleEndian(payload[2..], second);
        return Frame(type, payload);
    }

    public static byte[] ButtonFrame(ushort evdevButton, bool down)
    {
        Span<byte> payload = stackalloc byte[3];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, evdevButton);
        payload[2] = down ? (byte)1 : (byte)0;
        return Frame(MouseButton, payload);
    }

    // A picture to show in VR, or none (null): u16 width, u16 height, then
    // RGBA rows. The bitmap is 32 bpp ARGB, which Windows keeps as BGRA.
    public static byte[] BannerFrame(Bitmap? picture) =>
        Frame(Banner, picture == null ? ReadOnlySpan<byte>.Empty : Pixels(picture));

    // The warning the Frame shows by itself: 1 the first, 2 nearly empty.
    public static byte[] BatteryBannerFrame(byte level, Bitmap picture) =>
        Frame(BatteryBanner, Pixels(picture).Prepend(level).ToArray());

    static byte[] Pixels(Bitmap picture)
    {
        var payload = new byte[4 + picture.Width * picture.Height * 4];
        BinaryPrimitives.WriteUInt16LittleEndian(payload, (ushort)picture.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(payload.AsSpan(2), (ushort)picture.Height);
        var bits = picture.LockBits(new Rectangle(0, 0, picture.Width, picture.Height),
                                    System.Drawing.Imaging.ImageLockMode.ReadOnly,
                                    System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[picture.Width * 4];
            for (var y = 0; y < picture.Height; ++y)
            {
                System.Runtime.InteropServices.Marshal.Copy(bits.Scan0 + y * bits.Stride, row, 0, row.Length);
                var at = 4 + y * row.Length;
                for (var x = 0; x < row.Length; x += 4)
                {
                    payload[at + x] = row[x + 2];     // R
                    payload[at + x + 1] = row[x + 1]; // G
                    payload[at + x + 2] = row[x];     // B
                    payload[at + x + 3] = row[x + 3]; // A
                }
            }
        }
        finally
        {
            picture.UnlockBits(bits);
        }
        return payload;
    }

    public static byte[] ClipboardFrame(ulong seq, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var payload = new byte[8 + bytes.Length];
        BinaryPrimitives.WriteUInt64LittleEndian(payload, seq);
        bytes.CopyTo(payload, 8);
        return Frame(Clipboard, payload);
    }

    public static byte[] SettingsFrame(IEnumerable<KeyValuePair<string, string>> values)
    {
        var text = new StringBuilder();
        foreach (var (key, value) in values)
        {
            text.Append(key).Append('=').Append(value).Append('\n');
        }
        return Frame(Settings, Encoding.UTF8.GetBytes(text.ToString()));
    }

    // Reads one frame; null at end of stream. Throws on an oversized frame.
    public static (byte Type, byte[] Payload)? Read(Stream stream)
    {
        var header = new byte[HeaderSize];
        if (!ReadExactly(stream, header))
        {
            return null;
        }
        var length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(1));
        if (length > MaxPayload)
        {
            throw new InvalidDataException("oversized frame");
        }
        var payload = new byte[length];
        if (!ReadExactly(stream, payload))
        {
            return null;
        }
        return (header[0], payload);
    }

    static bool ReadExactly(Stream stream, byte[] buffer)
    {
        var have = 0;
        while (have < buffer.Length)
        {
            var got = stream.Read(buffer, have, buffer.Length - have);
            if (got <= 0)
            {
                return false;
            }
            have += got;
        }
        return true;
    }
}
