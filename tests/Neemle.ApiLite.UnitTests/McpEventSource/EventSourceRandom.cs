using System.Buffers.Binary;

namespace Neemle.ApiLite.Tests;

internal sealed class EventSourceRandom(long start, byte keyByte = 7) : McpRandomSource
{
    internal List<int> Asked { get; } = [];

    internal override void Fill(Span<byte> destination)
    {
        Asked.Add(destination.Length);
        if (destination.Length == sizeof(long)) BinaryPrimitives.WriteInt64BigEndian(destination, start);
        else destination.Fill(destination.Length == 32 ? keyByte : (byte)0xFB);
    }
}
