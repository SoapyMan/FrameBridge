using System.Buffers.Binary;

namespace FrameBridge;

// Frames written together, mouse motion joined to the motion just before it.
sealed class FrameBatch
{
    const int MoveSize = 9; // header, dx, dy

    byte[] bytes_ = new byte[1024];
    int lastMove_ = -1; // where the last frame starts, if it is motion

    public int Length { get; private set; }
    public ReadOnlySpan<byte> Bytes => bytes_.AsSpan(0, Length);

    public void Clear()
    {
        Length = 0;
        lastMove_ = -1;
    }

    public void Add(byte[] frame)
    {
        var move = frame.Length == MoveSize && frame[0] == Protocol.MouseMove;
        if (move && lastMove_ >= 0)
        {
            var last = bytes_.AsSpan(lastMove_ + 5, 4);
            var x = BinaryPrimitives.ReadInt16LittleEndian(last) + BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(5));
            var y = BinaryPrimitives.ReadInt16LittleEndian(last[2..]) + BinaryPrimitives.ReadInt16LittleEndian(frame.AsSpan(7));
            if (x == (short)x && y == (short)y)
            {
                BinaryPrimitives.WriteInt16LittleEndian(last, (short)x);
                BinaryPrimitives.WriteInt16LittleEndian(last[2..], (short)y);
                return;
            }
        }
        lastMove_ = move ? Length : -1;
        if (Length + frame.Length > bytes_.Length)
        {
            Array.Resize(ref bytes_, Math.Max(bytes_.Length * 2, Length + frame.Length));
        }
        frame.CopyTo(bytes_, Length);
        Length += frame.Length;
    }
}
