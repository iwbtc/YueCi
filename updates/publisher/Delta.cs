using System.Buffers.Binary;
using System.IO.Compression;

// The old file is sampled at regular intervals. Slide by one byte in the
// target until an anchor is found, then extend the exact match both ways.
// A shifted runtime or image is still reusable after changing the executable.
static class Delta
{
    const int MinMatch = 32;
    const int MaxCommands = 100_000;

    static ulong Anchor(byte[] b, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(offset));

    static void WriteInt(Stream stream, int n)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, n);
        stream.Write(bytes);
    }

    internal static bool Create(byte[] source, byte[] target, Stream destination)
    {
        int stride = Math.Clamp(source.Length / 16384, 64, 4096);
        var anchors = new Dictionary<ulong, int>(source.Length / stride + 1);
        for (int i = 0; i <= source.Length - MinMatch; i += stride)
            anchors.TryAdd(Anchor(source, i), i);

        using var z = new GZipStream(destination, CompressionLevel.Optimal, leaveOpen: true);
        z.Write("YCD1"u8);
        int cursor = 0, commands = 0;
        void Literal(int end)
        {
            if (cursor == end) return;
            z.WriteByte(2);
            WriteInt(z, end - cursor);
            z.Write(target, cursor, end - cursor);
            commands++;
        }
        for (int i = 0; i <= target.Length - MinMatch;)
        {
            if (!anchors.TryGetValue(Anchor(target, i), out int old))
            {
                i++;
                continue;
            }
            int length = target.AsSpan(i).CommonPrefixLength(source.AsSpan(old));
            if (length < MinMatch)
            {
                i++;
                continue;
            }
            int left = i;
            while (left > cursor && old > 0 && target[left - 1] == source[old - 1])
            {
                old--;
                left--;
            }
            Literal(left);
            z.WriteByte(1);
            WriteInt(z, old);
            WriteInt(z, i + length - left);
            if (++commands > MaxCommands) return false;
            cursor = i += length;
        }
        Literal(target.Length);
        z.WriteByte(0);
        return commands <= MaxCommands;
    }

    static int ReadInt(Stream stream)
    {
        Span<byte> bytes = stackalloc byte[4];
        stream.ReadExactly(bytes);
        return BinaryPrimitives.ReadInt32BigEndian(bytes);
    }

    // Reconstruct every byte in order against the original target without
    // allocating another full-size image. Fail publishing on any mismatch.
    internal static void Verify(Stream patch, byte[] source, byte[] target)
    {
        using var z = new GZipStream(patch, CompressionMode.Decompress, leaveOpen: true);
        byte[] buffer = new byte[65536];
        z.ReadExactly(buffer, 0, 4);
        if (!buffer.AsSpan(0,4).SequenceEqual("YCD1"u8)) throw new InvalidDataException("补丁头错误");
        int cursor = 0, commands = 0;
        for (int op = z.ReadByte(); op != 0; op = z.ReadByte())
        {
            if (op is not (1 or 2) || ++commands > MaxCommands) throw new InvalidDataException("补丁指令错误");
            int offset = op == 1 ? ReadInt(z) : 0;
            int count = ReadInt(z);
            if (count <= 0 || count > target.Length - cursor) throw new InvalidDataException("补丁长度错误");
            if (op == 1)
            {
                if (offset < 0 || offset > source.Length - count ||
                    !source.AsSpan(offset, count).SequenceEqual(target.AsSpan(cursor, count)))
                    throw new InvalidDataException("补丁复制内容错误");
            }
            else
            {
                for (int j = 0; j < count; j += buffer.Length)
                {
                    int n = Math.Min(buffer.Length, count - j);
                    z.ReadExactly(buffer, 0, n);
                    if (!buffer.AsSpan(0, n).SequenceEqual(target.AsSpan(cursor + j, n)))
                        throw new InvalidDataException("补丁新增内容错误");
                }
            }
            cursor += count;
        }
        if (cursor != target.Length || z.ReadByte() != -1) throw new InvalidDataException("补丁未完整还原");
    }
}
