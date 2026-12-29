// APIL-225 (probe, never merge): the gRPC endpoint on the shared framework alone: 5-byte framing, grpc-timeout,
// the request's and the deadline's cancellation in one token, the status in trailers. This is what the runtime would carry.
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.IO.Pipelines;
using System.Text;

namespace Probe.Server;

internal enum GrpcStatus
{
    Ok = 0,
    InvalidArgument = 3,
    DeadlineExceeded = 4,
    NotFound = 5,
    PermissionDenied = 7,
    ResourceExhausted = 8,
    Unimplemented = 12,
    Internal = 13,
}

internal sealed class GrpcFault(GrpcStatus status, string message) : Exception(message)
{
    public GrpcStatus Status => status;
}

// Why the token of a call fired first: the client reset the stream ("abort") or grpc-timeout ran out ("deadline").
internal sealed class CallInfo
{
    private string? _cause;

    public string? Cause => _cause;

    public void Fired(string cause) => Interlocked.CompareExchange(ref _cause, cause, null);
}

internal readonly record struct CallResult(GrpcStatus Status, string Message, byte[] Payload, string? Refusal)
{
    public static CallResult Ok(byte[] payload) => new(GrpcStatus.Ok, "", payload, null);

    public static CallResult Refused(GrpcStatus status, string message, string refusal) => new(status, message, [], refusal);
}

internal delegate Task<CallResult> UnaryMethod(ReadOnlyMemory<byte> request, CallInfo call, CancellationToken cancellation);

internal static class GrpcEndpoint
{
    public const int MaxMessageBytes = 64 * 1024;

    public static async Task Handle(HttpContext context, UnaryMethod? method)
    {
        var response = context.Response;
        var type = context.Request.ContentType;
        if (type is null || !(type == "application/grpc" || type == "application/grpc+proto"))
        {
            response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        response.ContentType = "application/grpc";
        try
        {
            if (method is null)
            {
                throw new GrpcFault(GrpcStatus.Unimplemented, "unknown method");
            }

            await Invoke(context, method);
        }
        catch (Exception) when (context.RequestAborted.IsCancellationRequested)
        {
            Console.WriteLine($"grpc {context.Request.Path}: the client reset the call");
        }
        catch (ProtoException error)
        {
            await Fail(context, GrpcStatus.InvalidArgument, error.Message);
        }
        catch (GrpcFault fault)
        {
            await Fail(context, fault.Status, fault.Message);
        }
        catch (Exception error)
        {
            Console.WriteLine($"grpc {context.Request.Path}: {error}");
            await Fail(context, GrpcStatus.Internal, "internal error");
        }
    }

    private static async Task Invoke(HttpContext context, UnaryMethod method)
    {
        var timeout = Timeout(context.Request.Headers["grpc-timeout"]);
        using var deadline = new CancellationTokenSource();
        if (timeout is { } after)
        {
            _ = after;
        }

        using var both = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, deadline.Token);
        // Registered after the linked source, so they run before it: the cause is set when the method sees the token.
        var call = new CallInfo();
        using var onAbort = context.RequestAborted.Register(() => call.Fired("abort"));
        using var onDeadline = deadline.Token.Register(() => call.Fired("deadline"));

        CallResult result;
        try
        {
            var message = await ReadMessage(context, both.Token);
            result = await method(message, call, both.Token);
        }
        catch (OperationCanceledException) when (call.Cause == "deadline")
        {
            throw new GrpcFault(GrpcStatus.DeadlineExceeded, "deadline exceeded");
        }

        if (result.Status != GrpcStatus.Ok)
        {
            await Fail(context, result.Status, result.Message, result.Refusal);
            return;
        }

        // The answer is whole in a buffer before anything is sent, so an encode error is still a clean status.
        var body = context.Response.BodyWriter;
        var frame = body.GetSpan(5 + result.Payload.Length);
        frame[0] = 0;
        BinaryPrimitives.WriteUInt32BigEndian(frame[1..], (uint)result.Payload.Length);
        result.Payload.CopyTo(frame[5..]);
        body.Advance(5 + result.Payload.Length);
        await body.FlushAsync(context.RequestAborted);
        context.Response.AppendTrailer("grpc-status", "0");
        Console.WriteLine($"grpc {context.Request.Path} status=0");
    }

    // One message, then the end of the stream. A length above the limit is refused before a buffer exists for it.
    private static async Task<byte[]> ReadMessage(HttpContext context, CancellationToken cancellation)
    {
        var reader = context.Request.BodyReader;
        var head = await reader.ReadAtLeastAsync(5, cancellation);
        if (head.Buffer.Length < 5)
        {
            throw new ProtoException("message cut short");
        }

        // From here to the refusal nothing is awaited, so this thread's counter holds only what the decision allocated
        // (managed memory; a native allocation would not be counted).
        var before = GC.GetAllocatedBytesForCurrentThread();
        var (flag, length) = Prefix(head.Buffer);
        reader.AdvanceTo(head.Buffer.GetPosition(5));
        GC.KeepAlive(length <= int.MaxValue ? new byte[length] : null);
        if (flag != 0)
        {
            throw new GrpcFault(GrpcStatus.Unimplemented, "compressed messages are not supported");
        }

        if (length > MaxMessageBytes)
        {
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            context.Response.Headers.Append("probe-allocated-bytes", allocated.ToString(CultureInfo.InvariantCulture));
            Console.WriteLine($"grpc refused a prefix of {length} bytes above {MaxMessageBytes}, {allocated} bytes allocated while deciding");
            throw new GrpcFault(GrpcStatus.ResourceExhausted, "message is above the size limit");
        }

        var message = new byte[length];
        var filled = 0;
        while (filled < message.Length)
        {
            var read = await reader.ReadAsync(cancellation);
            var part = read.Buffer.Slice(0, Math.Min(read.Buffer.Length, message.Length - filled));
            part.CopyTo(message.AsSpan(filled));
            filled += (int)part.Length;
            reader.AdvanceTo(part.End);
            if (filled < message.Length && read.IsCompleted)
            {
                throw new ProtoException("message cut short");
            }
        }

        while (true)
        {
            var rest = await reader.ReadAsync(cancellation);
            if (!rest.Buffer.IsEmpty)
            {
                throw new ProtoException("more than one message in a unary call");
            }

            reader.AdvanceTo(rest.Buffer.End);
            if (rest.IsCompleted)
            {
                return message;
            }
        }
    }

    private static (byte Flag, uint Length) Prefix(ReadOnlySequence<byte> buffer)
    {
        Span<byte> prefix = stackalloc byte[5];
        buffer.Slice(0, 5).CopyTo(prefix);
        return (prefix[0], BinaryPrimitives.ReadUInt32BigEndian(prefix[1..]));
    }

    private static TimeSpan? Timeout(string? header)
    {
        if (header is null)
        {
            return null;
        }

        if (header.Length is < 2 or > 9 ||
            !long.TryParse(header.AsSpan(0, header.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var amount))
        {
            throw new ProtoException("grpc-timeout is not readable");
        }

        var seconds = header[^1] switch
        {
            'H' => amount * 3600d,
            'M' => amount * 60d,
            'S' => amount,
            'm' => amount / 1e3,
            'u' => amount / 1e6,
            'n' => amount / 1e9,
            _ => throw new ProtoException("grpc-timeout is not readable"),
        };
        // A timer takes about 49 days at most; a longer bound is no bound.
        return TimeSpan.FromSeconds(Math.Min(seconds, TimeSpan.FromDays(40).TotalSeconds));
    }

    // A status without a message body: headers, then the status in trailers.
    private static async Task Fail(HttpContext context, GrpcStatus status, string message, string? refusal = null)
    {
        var response = context.Response;
        Console.WriteLine($"grpc {context.Request.Path} status={(int)status} {message}");
        if (context.RequestAborted.IsCancellationRequested || response.HasStarted)
        {
            return;
        }

        if (refusal is not null)
        {
            response.Headers.Append("grpc-status", ((int)status).ToString(CultureInfo.InvariantCulture));
            response.Headers.Append("grpc-message", Percent(message));
            response.Headers.Append("probe-refusal", refusal);
            return;
        }

        await response.StartAsync();
        response.AppendTrailer("grpc-status", ((int)status).ToString(CultureInfo.InvariantCulture));
        response.AppendTrailer("grpc-message", Percent(message));
        if (refusal is not null)
        {
            response.AppendTrailer("probe-refusal", refusal);
        }
    }

    // grpc-message is the UTF-8 text with every byte outside space..'~', and '%' itself, written as %XX.
    private static string Percent(string message)
    {
        var text = new StringBuilder();
        foreach (var value in Encoding.UTF8.GetBytes(message))
        {
            if (value is >= 0x20 and <= 0x7E && value != '%')
            {
                text.Append((char)value);
            }
            else
            {
                text.Append('%').Append(value.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return text.ToString();
    }
}
