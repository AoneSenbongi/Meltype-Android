// SPDX-License-Identifier: GPL-3.0-or-later
using System.Buffers.Binary;

namespace Meltype.AndroidCore;

/// <summary>Mozc JNI のコマンド包みを Core の JSON ヘルパー境界へ変換する。</summary>
public static class AndroidMozcWire
{
    public static byte[] WrapInput(byte[] input)
    {
        using var stream = new MemoryStream(input.Length + 8);
        WriteVarint(stream, (1u << 3) | 2u);
        WriteVarint(stream, (uint)input.Length);
        stream.Write(input);
        return stream.ToArray();
    }

    public static byte[] ReadOutput(byte[] command)
    {
        var offset = 0;
        while (offset < command.Length)
        {
            var tag = ReadVarint(command, ref offset);
            var field = (int)(tag >> 3);
            var wire = (int)(tag & 7);
            if (wire == 2)
            {
                var length = checked((int)ReadVarint(command, ref offset));
                if (length < 0 || offset + length > command.Length) throw new InvalidDataException("Invalid Mozc JNI response length");
                if (field == 2) return command.AsSpan(offset, length).ToArray();
                offset += length;
            }
            else if (wire == 0) _ = ReadVarint(command, ref offset);
            else if (wire == 1) offset = checked(offset + 8);
            else if (wire == 5) offset = checked(offset + 4);
            else throw new InvalidDataException("Unsupported Mozc JNI response field");
            if (offset > command.Length) throw new InvalidDataException("Truncated Mozc JNI response");
        }
        return [];
    }

    private static void WriteVarint(Stream stream, uint value)
    {
        while (value >= 0x80) { stream.WriteByte((byte)(value | 0x80)); value >>= 7; }
        stream.WriteByte((byte)value);
    }

    private static uint ReadVarint(byte[] bytes, ref int offset)
    {
        uint value = 0;
        for (var shift = 0; shift < 35; shift += 7)
        {
            if (offset >= bytes.Length) throw new InvalidDataException("Truncated Mozc JNI response varint");
            var b = bytes[offset++];
            if (shift == 28 && b > 0x0f) throw new InvalidDataException("Mozc JNI response varint overflow");
            value |= (uint)(b & 0x7f) << shift;
            if (b < 0x80) return value;
        }
        throw new InvalidDataException("Mozc JNI response varint overflow");
    }
}
