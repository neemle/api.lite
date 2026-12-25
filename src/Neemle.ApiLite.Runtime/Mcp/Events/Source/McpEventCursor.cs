using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Neemle.ApiLite;

internal sealed class McpEventCursor(byte[] key)
{
    internal const int MaxLength = 547;
    private const int TagBytes = 16;
    private const int NameAt = sizeof(ushort);
    private const int Fixed = NameAt + sizeof(long) + TagBytes;

    private int decoded;

    internal int Decoded => Volatile.Read(ref decoded);

    private static ReadOnlySpan<byte> Label => "neemle.apilite.mcp.events.cursor.v1\0"u8;

    internal static string Base64Url(ReadOnlySpan<byte> bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal string Write(string name, long position)
    {
        var text = Encoding.UTF8.GetBytes(name);
        var bytes = new byte[Fixed + text.Length];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)text.Length);
        text.CopyTo(bytes, NameAt);
        BinaryPrimitives.WriteInt64BigEndian(bytes.AsSpan(NameAt + text.Length), position);
        Tag(bytes.AsSpan(0, bytes.Length - TagBytes)).CopyTo(bytes, bytes.Length - TagBytes);
        return Base64Url(bytes);
    }

    internal bool TryRead(string cursor, string name, out long position)
    {
        position = 0;
        if (Decode(cursor) is not { } bytes || bytes.Length < Fixed) return false;
        var length = bytes.Length - Fixed;
        if (BinaryPrimitives.ReadUInt16BigEndian(bytes) != length) return false;
        var tag = bytes.AsSpan(bytes.Length - TagBytes);
        if (!CryptographicOperations.FixedTimeEquals(Tag(bytes.AsSpan(0, bytes.Length - TagBytes)), tag)) return false;
        if (!McpEventNames.Comparer.Equals(Encoding.UTF8.GetString(bytes, NameAt, length), name)) return false;
        position = BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(NameAt + length));
        return true;
    }

    private byte[]? Decode(string cursor)
    {
        if (cursor.Length > MaxLength || cursor.Length % 4 == 1 || !cursor.All(IsUrlSafe)) return null;
        Interlocked.Increment(ref decoded);
        var standard = cursor.Replace('-', '+').Replace('_', '/');
        var bytes = Convert.FromBase64String(standard.PadRight((standard.Length + 3) / 4 * 4, '='));
        return Base64Url(bytes) == cursor ? bytes : null;
    }

    private static bool IsUrlSafe(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    private byte[] Tag(ReadOnlySpan<byte> body)
    {
        byte[] signed = [.. Label, .. body];
        return HMACSHA256.HashData(key, signed)[..TagBytes];
    }
}
