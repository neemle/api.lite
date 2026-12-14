using System.Buffers;

namespace Neemle.ApiLite;

internal static class McpSseFrame
{
    private const byte SeparatorLead = 0xE2;

    private const int SeparatorBytes = 3;

    internal static ReadOnlyMemory<byte> KeepAlive { get; } = ": keep-alive\n\n"u8.ToArray();

    internal static ReadOnlyMemory<byte> Message(ReadOnlySpan<byte> json)
    {
        var frame = new ArrayBufferWriter<byte>();
        frame.Write("event: message\ndata: "u8);
        while (json.IndexOfAny((byte)'\n', (byte)'\r', SeparatorLead) is >= 0 and var at)
        {
            frame.Write(json[..at]);
            json = json[(at + Rewrite(frame, json[at..]))..];
        }

        frame.Write(json);
        frame.Write("\n\n"u8);
        return frame.WrittenMemory;
    }

    private static int Rewrite(ArrayBufferWriter<byte> frame, ReadOnlySpan<byte> rest)
    {
        if (rest[0] != SeparatorLead) return 1;
        if (rest.StartsWith("\u2028"u8)) return Escape(frame, "\\u2028"u8);
        if (rest.StartsWith("\u2029"u8)) return Escape(frame, "\\u2029"u8);
        frame.Write(rest[..1]);
        return 1;
    }

    private static int Escape(ArrayBufferWriter<byte> frame, ReadOnlySpan<byte> escaped)
    {
        frame.Write(escaped);
        return SeparatorBytes;
    }
}
