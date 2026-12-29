// APIL-225 (probe, never merge): the protobuf primitives, over spans. This is what the runtime would carry.
using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace Probe.Server;

internal sealed class ProtoException(string message) : Exception(message);

internal ref struct ProtoReader
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private ReadOnlySpan<byte> _rest;

    public ProtoReader(ReadOnlySpan<byte> data) => _rest = data;

    public readonly bool End => _rest.IsEmpty;

    public (int Field, int Wire) Tag()
    {
        var tag = Varint();
        var field = tag >> 3;
        if (field is 0 or > 536_870_911)
        {
            throw new ProtoException("field number out of range");
        }

        return ((int)field, (int)(tag & 7));
    }

    public ulong Varint()
    {
        ulong value = 0;
        for (var shift = 0; shift < 70; shift += 7)
        {
            var next = Take(1)[0];
            if (shift == 63 && next > 1)
            {
                break;
            }

            value |= (ulong)(next & 0x7F) << shift;
            if (next < 0x80)
            {
                return value;
            }
        }

        throw new ProtoException("number too long");
    }

    public int Int32()
    {
        var value = (long)Varint();
        return value is >= int.MinValue and <= int.MaxValue ? (int)value : throw new ProtoException("int32 out of range");
    }

    public ReadOnlySpan<byte> Bytes()
    {
        var length = Varint();
        return length <= (ulong)_rest.Length ? Take((int)length) : throw new ProtoException("message cut short");
    }

    public string Text()
    {
        var bytes = Bytes();
        try
        {
            return Utf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            throw new ProtoException("text is not UTF-8");
        }
    }

    public double Double() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    // Unknown fields are skipped: that is how proto3 evolves.
    public void Skip(int wire)
    {
        switch (wire)
        {
            case 0: Varint(); break;
            case 1: Take(8); break;
            case 2: Bytes(); break;
            case 5: Take(4); break;
            default: throw new ProtoException("unsupported wire type");
        }
    }

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count > _rest.Length)
        {
            throw new ProtoException("message cut short");
        }

        var taken = _rest[..count];
        _rest = _rest[count..];
        return taken;
    }
}

internal static class ProtoWriter
{
    public static void Varint(IBufferWriter<byte> to, ulong value)
    {
        var span = to.GetSpan(10);
        var count = 0;
        while (value >= 0x80)
        {
            span[count++] = (byte)(value | 0x80);
            value >>= 7;
        }

        span[count++] = (byte)value;
        to.Advance(count);
    }

    private static void Tag(IBufferWriter<byte> to, int field, int wire) => Varint(to, (ulong)((field << 3) | wire));

    public static void Number(IBufferWriter<byte> to, int field, long value)
    {
        Tag(to, field, 0);
        Varint(to, (ulong)value);
    }

    public static void Double(IBufferWriter<byte> to, int field, double value)
    {
        Tag(to, field, 1);
        BinaryPrimitives.WriteDoubleLittleEndian(to.GetSpan(8), value);
        to.Advance(8);
    }

    public static void Bytes(IBufferWriter<byte> to, int field, ReadOnlySpan<byte> value)
    {
        Tag(to, field, 2);
        Varint(to, (ulong)value.Length);
        to.Write(value);
    }

    public static void Text(IBufferWriter<byte> to, int field, string value) => Bytes(to, field, Encoding.UTF8.GetBytes(value));
}
