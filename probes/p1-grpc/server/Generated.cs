// APIL-225 (probe, never merge): written by hand in the shape the generator would write: argument records, message
// codecs, one method per operation and the mapping of the service inside its own path.
using System.Buffers;

namespace Probe.Server;

internal sealed record InnerArgs(string Note);

internal sealed record SampleArgs(
    string Name,
    int Count,
    long Total,
    bool Active,
    double Ratio,
    IReadOnlyList<string> Tags,
    IReadOnlyList<int> Numbers,
    InnerArgs? Inner,
    DateTimeOffset? At,
    int? Limit);

internal static class Codec
{
    public static SampleArgs DecodeSample(ReadOnlySpan<byte> data)
    {
        var reader = new ProtoReader(data);
        var seen = 0u;
        var name = "";
        var count = 0;
        var total = 0L;
        var active = false;
        var ratio = 0d;
        var tags = new List<string>();
        var numbers = new List<int>();
        InnerArgs? inner = null;
        DateTimeOffset? at = null;
        int? limit = null;
        while (!reader.End)
        {
            var (field, wire) = reader.Tag();
            switch (field)
            {
                case 1:
                    Single(ref seen, field, wire, 2, "name");
                    name = reader.Text();
                    break;
                case 2:
                    Single(ref seen, field, wire, 0, "count");
                    count = reader.Int32();
                    break;
                case 3:
                    Single(ref seen, field, wire, 0, "total");
                    total = (long)reader.Varint();
                    break;
                case 4:
                    Single(ref seen, field, wire, 0, "active");
                    active = reader.Varint() != 0;
                    break;
                case 5:
                    Single(ref seen, field, wire, 1, "ratio");
                    ratio = reader.Double();
                    break;
                case 6:
                    Wire(wire, 2, "tags");
                    tags.Add(reader.Text());
                    break;
                case 7 when wire == 2:
                    var packed = new ProtoReader(reader.Bytes());
                    while (!packed.End)
                    {
                        numbers.Add(packed.Int32());
                    }

                    break;
                case 7:
                    Wire(wire, 0, "numbers");
                    numbers.Add(reader.Int32());
                    break;
                case 8:
                    Single(ref seen, field, wire, 2, "inner");
                    inner = DecodeInner(reader.Bytes());
                    break;
                case 9:
                    Single(ref seen, field, wire, 2, "at");
                    at = DecodeTimestamp(reader.Bytes());
                    break;
                case 10:
                    Single(ref seen, field, wire, 0, "limit");
                    limit = reader.Int32();
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        return new SampleArgs(name, count, total, active, ratio, tags, numbers, inner, at, limit);
    }

    public static byte[] EncodeSample(SampleArgs value)
    {
        var to = new ArrayBufferWriter<byte>();
        if (value.Name.Length > 0) ProtoWriter.Text(to, 1, value.Name);
        if (value.Count != 0) ProtoWriter.Number(to, 2, value.Count);
        if (value.Total != 0) ProtoWriter.Number(to, 3, value.Total);
        if (value.Active) ProtoWriter.Number(to, 4, 1);
        if (BitConverter.DoubleToInt64Bits(value.Ratio) != 0) ProtoWriter.Double(to, 5, value.Ratio);
        foreach (var tag in value.Tags) ProtoWriter.Text(to, 6, tag);
        if (value.Numbers.Count > 0)
        {
            var packed = new ArrayBufferWriter<byte>();
            foreach (var number in value.Numbers) ProtoWriter.Varint(packed, (ulong)(long)number);
            ProtoWriter.Bytes(to, 7, packed.WrittenSpan);
        }

        if (value.Inner is { } inner)
        {
            var nested = new ArrayBufferWriter<byte>();
            if (inner.Note.Length > 0) ProtoWriter.Text(nested, 1, inner.Note);
            ProtoWriter.Bytes(to, 8, nested.WrittenSpan);
        }

        if (value.At is { } at)
        {
            var nested = new ArrayBufferWriter<byte>();
            var seconds = at.ToUnixTimeSeconds();
            var nanos = at.UtcTicks % TimeSpan.TicksPerSecond * 100;
            if (seconds != 0) ProtoWriter.Number(nested, 1, seconds);
            if (nanos != 0) ProtoWriter.Number(nested, 2, nanos);
            ProtoWriter.Bytes(to, 9, nested.WrittenSpan);
        }

        if (value.Limit is { } limit) ProtoWriter.Number(to, 10, limit);
        return to.WrittenSpan.ToArray();
    }

    // A message with string field 1 and, for WaitRequest, int32 field 2.
    public static (string Key, int DelayMs) DecodeKeyed(ReadOnlySpan<byte> data)
    {
        var reader = new ProtoReader(data);
        var seen = 0u;
        var key = "";
        var delay = 0;
        while (!reader.End)
        {
            var (field, wire) = reader.Tag();
            switch (field)
            {
                case 1:
                    Single(ref seen, field, wire, 2, "key");
                    key = reader.Text();
                    break;
                case 2:
                    Single(ref seen, field, wire, 0, "delay_ms");
                    delay = reader.Int32();
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        return (key, delay);
    }

    public static void DecodeEmpty(ReadOnlySpan<byte> data)
    {
        var reader = new ProtoReader(data);
        while (!reader.End)
        {
            reader.Skip(reader.Tag().Wire);
        }
    }

    public static byte[] EncodeText(string value)
    {
        var to = new ArrayBufferWriter<byte>();
        if (value.Length > 0) ProtoWriter.Text(to, 1, value);
        return to.WrittenSpan.ToArray();
    }

    private static InnerArgs DecodeInner(ReadOnlySpan<byte> data)
    {
        var reader = new ProtoReader(data);
        var seen = 0u;
        var note = "";
        while (!reader.End)
        {
            var (field, wire) = reader.Tag();
            if (field == 1)
            {
                Single(ref seen, field, wire, 2, "inner.note");
                note = reader.Text();
            }
            else
            {
                reader.Skip(wire);
            }
        }

        return new InnerArgs(note);
    }

    private static DateTimeOffset DecodeTimestamp(ReadOnlySpan<byte> data)
    {
        var reader = new ProtoReader(data);
        var seen = 0u;
        var seconds = 0L;
        var nanos = 0;
        while (!reader.End)
        {
            var (field, wire) = reader.Tag();
            switch (field)
            {
                case 1:
                    Single(ref seen, field, wire, 0, "at.seconds");
                    seconds = (long)reader.Varint();
                    break;
                case 2:
                    Single(ref seen, field, wire, 0, "at.nanos");
                    nanos = reader.Int32();
                    break;
                default:
                    reader.Skip(wire);
                    break;
            }
        }

        // 0001-01-01T00:00:00Z .. 9999-12-31T23:59:59Z, the range of the timestamp message.
        if (seconds is < -62_135_596_800 or > 253_402_300_799 || nanos is < 0 or > 999_999_999)
        {
            throw new ProtoException("field 'at' out of range");
        }

        return DateTimeOffset.FromUnixTimeSeconds(seconds).AddTicks(nanos / 100);
    }

    private static void Wire(int actual, int expected, string name)
    {
        if (actual != expected)
        {
            throw new ProtoException($"field '{name}' has the wrong wire type");
        }
    }

    // A singular field sent twice is refused, never "last one wins".
    private static void Single(ref uint seen, int field, int actual, int expected, string name)
    {
        Wire(actual, expected, name);
        var bit = 1u << field;
        if ((seen & bit) != 0)
        {
            throw new ProtoException($"field '{name}' sent twice");
        }

        seen |= bit;
    }
}

internal static class ProbeService
{
    private const string Path = "/probe.v1.Probe/";

    public static void Map(WebApplication app)
    {
        Method(app, "Echo", static (request, _, _) =>
            Task.FromResult(CallResult.Ok(Codec.EncodeSample(Actions.Echo(Codec.DecodeSample(request.Span))))));

        Method(app, "Refuse", static (request, _, _) =>
        {
            Codec.DecodeEmpty(request.Span);
            return Task.FromResult(CallResult.Refused(GrpcStatus.PermissionDenied, Actions.Refusal, "permission"));
        });

        Method(app, "Wait", static async (request, call, cancellation) =>
        {
            var (key, delay) = Codec.DecodeKeyed(request.Span);
            await Actions.Wait(key, delay, call, cancellation);
            return CallResult.Ok([]);
        });

        Method(app, "Outcome", static (request, _, _) =>
            Task.FromResult(CallResult.Ok(Codec.EncodeText(Actions.Outcome(Codec.DecodeKeyed(request.Span).Key)))));

        Method(app, "Contract", static (request, _, _) =>
        {
            Codec.DecodeEmpty(request.Span);
            return Task.FromResult(CallResult.Ok(Codec.EncodeText(Actions.Contract())));
        });

        // The fallback stays inside the service's own path; every other path is the host's.
        app.MapPost(Path + "{method}", new RequestDelegate(static context => GrpcEndpoint.Handle(context, null)));
    }

    private static void Method(WebApplication app, string name, UnaryMethod method) =>
        app.MapPost(Path + name, new RequestDelegate(context => GrpcEndpoint.Handle(context, method)));
}
