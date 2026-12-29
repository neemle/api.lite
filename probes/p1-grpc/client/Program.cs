// APIL-225 (probe, never merge): the stock .NET gRPC client. Malformed messages go through the same client with a
// byte marshaller; what the library cannot send (a cut frame, a huge length prefix, a bare grpc-timeout) goes through
// HttpClient over HTTP/2. One PASS or FAIL line per case; the exit code is 0 only when every case passed.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using GrpcProbe.V1;

const string Refusal = "Refused: 100% sure, not yours — über";
const string Service = "probe.v1.Probe";

var host = Environment.GetEnvironmentVariable("SERVER_HOST") ?? "server";
var address = new Uri($"http://{host}:8080");
using var channel = GrpcChannel.ForAddress(address);
var client = new Probe.ProbeClient(channel);
using var http = new HttpClient { BaseAddress = address, Timeout = TimeSpan.FromSeconds(20) };
var bytes = Marshallers.Create<byte[]>(value => value, value => value);
var failed = 0;

await Case("echo", async () =>
{
    var sent = new Sample
    {
        Name = "Ünï ☃",
        Count = -7,
        Total = 9007199254740993,
        Active = true,
        Ratio = 0.1,
        Inner = new Inner { Note = "n" },
        At = new Timestamp { Seconds = 1798495200, Nanos = 123456700 },
        Limit = 0,
    };
    sent.Tags.AddRange(["a", "", "c"]);
    sent.Numbers.AddRange([1, -2, 300000]);
    var reply = await client.EchoAsync(sent, deadline: Soon());
    var expected = sent.Clone();
    expected.Name = "echo:" + sent.Name;
    Console.WriteLine($"  ANSWER {Convert.ToHexString(reply.ToByteArray())}");
    Require(reply.Equals(expected) && reply.HasLimit, $"got {reply}");
});

await Case("contract", async () =>
{
    var reply = await client.ContractAsync(new ContractRequest(), deadline: Soon());
    Require(reply.Proto == File.ReadAllText("/app/probe.proto"), "the served probe.proto is not the one the client was generated from");
});

await Case("http1-refused", async () =>
{
    try
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/") { Version = HttpVersion.Version11, VersionPolicy = HttpVersionPolicy.RequestVersionExact };
        using var response = await http.SendAsync(request);
        Console.WriteLine($"  HTTP/1.1 got {(int)response.StatusCode} '{await response.Content.ReadAsStringAsync()}'");
        Require(!response.IsSuccessStatusCode, "an HTTP/1.1 request was served");
    }
    catch (HttpRequestException error)
    {
        Console.WriteLine($"  HTTP/1.1 failed: {error.Message}");
    }
});

await Case("content-type", async () =>
{
    using var request = Post("Echo", new ByteArrayContent(Frame([])), "text/plain");
    using var response = await http.SendAsync(request);
    Require(response.StatusCode == HttpStatusCode.UnsupportedMediaType, $"got {(int)response.StatusCode}");
});

await Case("unknown-method", async () =>
{
    await Expect(StatusCode.Unimplemented, () => Raw("Nope", []));
    await StillAnswers();
});

await Case("unknown-field", async () =>
{
    // name "u", field 100 (varint) and field 101 (bytes), neither in the contract.
    var reply = Sample.Parser.ParseFrom(await Raw("Echo", [0x0A, 0x01, (byte)'u', 0xA0, 0x06, 0x01, 0xAA, 0x06, 0x01, 0x78]));
    Require(reply.Name == "echo:u", $"got {reply}");
});

await Case("refusal", async () =>
{
    var error = await Expect(StatusCode.PermissionDenied, async () => await client.RefuseAsync(new RefuseRequest(), deadline: Soon()));
    Require(error.Status.Detail == Refusal, $"message '{error.Status.Detail}'");
    Require(error.Trailers.GetValue("probe-refusal") == "permission", "no probe-refusal trailer");
});

await Case("refusal-trailers", async () =>
{
    var answer = await Send("Refuse", new ByteArrayContent(Frame([])));
    Console.WriteLine($"  trailers: {answer.TrailerText}");
    Require(answer.Trailer("grpc-status") == "7", "no grpc-status 7 in the trailers");
    Require(answer.Trailer("grpc-message") == "Refused: 100%25 sure, not yours %E2%80%94 %C3%BCber", "grpc-message differs");
    Require(answer.Header("grpc-status") is null, "grpc-status is in the headers");
});

await Case("deadline", async () =>
{
    var watch = Stopwatch.StartNew();
    await Expect(StatusCode.DeadlineExceeded, async () =>
        await client.WaitAsync(new WaitRequest { Key = "dotnet-deadline", DelayMs = 30000 }, deadline: DateTime.UtcNow.AddSeconds(2)));
    var state = await Until("dotnet-deadline", value => value is not ("none" or "running"));
    Console.WriteLine($"  after {watch.ElapsedMilliseconds} ms the server's token had fired: {state}");
    Require(state is "abort" or "deadline", $"server state {state}");
});

await Case("cancel", async () =>
{
    using var cancel = new CancellationTokenSource();
    using var call = client.WaitAsync(new WaitRequest { Key = "dotnet-cancel", DelayMs = 30000 }, cancellationToken: cancel.Token);
    var pending = call.ResponseAsync;
    Require(await Until("dotnet-cancel", value => value == "running") == "running", "the call did not reach the action");
    await cancel.CancelAsync();
    await Expect(StatusCode.Cancelled, async () => await pending);
    var state = await Until("dotnet-cancel", value => value != "running");
    Console.WriteLine($"  the server's token had fired: {state}");
    Require(state == "abort", $"server state {state}");
});

await Case("deadline-server", async () =>
{
    // The client keeps waiting, so only the server's own reading of grpc-timeout can end this call.
    var watch = Stopwatch.StartNew();
    var request = Frame(new WaitRequest { Key = "raw-deadline", DelayMs = 30000 }.ToByteArray());
    var answer = await Send("Wait", new ByteArrayContent(request), "500m");
    var state = await Until("raw-deadline", value => value is not ("none" or "running"));
    Console.WriteLine($"  after {watch.ElapsedMilliseconds} ms: {answer.TrailerText}; server state {state}");
    Require(answer.Trailer("grpc-status") == "4", "no grpc-status 4");
    Require(state == "deadline", $"server state {state}");
    Require(watch.ElapsedMilliseconds < 10000, "too late");
});

await Case("repeated-field", async () =>
{
    // name twice, inner (a message) twice, the optional limit twice.
    foreach (var message in new byte[][] { [0x0A, 0x01, 0x61, 0x0A, 0x01, 0x62], [0x42, 0x00, 0x42, 0x00], [0x50, 0x01, 0x50, 0x02] })
    {
        var error = await Expect(StatusCode.InvalidArgument, () => Raw("Echo", message));
        Console.WriteLine($"  {Convert.ToHexString(message)}: {error.Status.Detail}");
        await StillAnswers();
    }
});

await Case("cut-field", async () =>
{
    // name claims 5 bytes and has 2; a number ends inside; the text inside inner is cut.
    foreach (var message in new byte[][] { [0x0A, 0x05, 0x61, 0x62], [0x10, 0xFF], [0x42, 0x03, 0x0A, 0x05, 0x78] })
    {
        var error = await Expect(StatusCode.InvalidArgument, () => Raw("Echo", message));
        Console.WriteLine($"  {Convert.ToHexString(message)}: {error.Status.Detail}");
        await StillAnswers();
    }
});

await Case("cut-frame", async () =>
{
    // A prefix that promises 10 bytes and brings 3; a prefix that ends after 3 bytes.
    foreach (var body in new byte[][] { [0, 0, 0, 0, 10, 0x0A, 0x01, 0x61], [0, 0, 0] })
    {
        var answer = await Send("Echo", new ByteArrayContent(body));
        Console.WriteLine($"  {Convert.ToHexString(body)}: {answer.TrailerText}");
        Require(answer.Trailer("grpc-status") == "3", "no grpc-status 3");
        await StillAnswers();
    }
});

await Case("over-limit", async () =>
{
    var error = await Expect(StatusCode.ResourceExhausted, async () =>
        await client.EchoAsync(new Sample { Name = new string('x', 100_000) }, deadline: Soon()));
    Console.WriteLine($"  {error.Status.Detail}");
    await StillAnswers();
});

await Case("over-limit-prefix", async () =>
{
    // Only the prefix is sent and the stream stays open: an answer can only come from the prefix.
    foreach (var claimed in new[] { 64u * 1024 + 1, 1u << 30, uint.MaxValue })
    {
        var prefix = new byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(prefix.AsSpan(1), claimed);
        var watch = Stopwatch.StartNew();
        var answer = await Send("Echo", new HeldContent(prefix));
        var allocated = answer.Header("probe-allocated-bytes");
        Console.WriteLine($"  claimed {claimed} bytes, answered in {watch.ElapsedMilliseconds} ms: {answer.TrailerText}; server allocated {allocated ?? "?"} bytes");
        Require(answer.Trailer("grpc-status") == "8", "no grpc-status 8");
        Require(watch.ElapsedMilliseconds < 5000, "too late");
        // Less than the smallest length above the limit, so no buffer for any claimed length fits under the bound.
        Require(long.TryParse(allocated, out var count) && count < 64 * 1024, "the server allocated for the claimed length");
        await StillAnswers();
    }
});

return failed == 0 ? 0 : 1;

async Task Case(string name, Func<Task> body)
{
    try
    {
        await body().WaitAsync(TimeSpan.FromSeconds(30));
        Console.WriteLine($"PASS {name}");
    }
    catch (TimeoutException error)
    {
        // The abandoned case is still running and could disturb the next one: stop here, the rest has no PASS line.
        Console.WriteLine($"FAIL {name}");
        Console.WriteLine($"  {error.Message} No later case runs.");
        Environment.Exit(1);
    }
    catch (Exception error)
    {
        Console.WriteLine($"FAIL {name}");
        Console.WriteLine($"  {error.GetType().Name}: {error.Message}");
        failed++;
    }
}

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

static DateTime Soon() => DateTime.UtcNow.AddSeconds(10);

static byte[] Frame(byte[] message)
{
    var frame = new byte[5 + message.Length];
    BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(1), (uint)message.Length);
    message.CopyTo(frame, 5);
    return frame;
}

async Task<byte[]> Raw(string method, byte[] message)
{
    var call = new Method<byte[], byte[]>(MethodType.Unary, Service, method, bytes, bytes);
    return await channel.CreateCallInvoker().AsyncUnaryCall(call, null, new CallOptions(deadline: Soon()), message);
}

async Task<RpcException> Expect(StatusCode status, Func<Task> call)
{
    try
    {
        await call();
    }
    catch (RpcException error) when (error.StatusCode == status)
    {
        return error;
    }

    throw new InvalidOperationException($"the call succeeded, expected {status}");
}

async Task StillAnswers()
{
    var reply = await client.EchoAsync(new Sample { Name = "again" }, deadline: Soon());
    Require(reply.Name == "echo:again", "the server no longer answers");
}

async Task<string> Until(string key, Func<string, bool> done)
{
    var watch = Stopwatch.StartNew();
    while (true)
    {
        var state = (await client.OutcomeAsync(new OutcomeRequest { Key = key }, deadline: Soon())).State;
        if (done(state) || watch.Elapsed > TimeSpan.FromSeconds(10))
        {
            return state;
        }

        await Task.Delay(100);
    }
}

HttpRequestMessage Post(string method, HttpContent content, string contentType = "application/grpc")
{
    content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
    var request = new HttpRequestMessage(HttpMethod.Post, $"/{Service}/{method}")
    {
        Version = HttpVersion.Version20,
        VersionPolicy = HttpVersionPolicy.RequestVersionExact,
        Content = content,
    };
    request.Headers.TE.Add(new TransferCodingWithQualityHeaderValue("trailers"));
    return request;
}

async Task<Answer> Send(string method, HttpContent content, string? timeout = null)
{
    using var request = Post(method, content);
    if (timeout is not null)
    {
        request.Headers.TryAddWithoutValidation("grpc-timeout", timeout);
    }

    using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    Require(response.StatusCode == HttpStatusCode.OK, $"HTTP {(int)response.StatusCode}");
    // Trailers exist only once the body has been read to its end.
    await response.Content.ReadAsByteArrayAsync();
    return new Answer(
        response.Headers.ToDictionary(header => header.Key, header => string.Join(",", header.Value), StringComparer.OrdinalIgnoreCase),
        response.TrailingHeaders.ToDictionary(header => header.Key, header => string.Join(",", header.Value), StringComparer.OrdinalIgnoreCase));
}

internal sealed record Answer(Dictionary<string, string> Headers, Dictionary<string, string> Trailers)
{
    public string? Header(string name) => Headers.GetValueOrDefault(name);

    public string? Trailer(string name) => Trailers.GetValueOrDefault(name);

    public string TrailerText => string.Join(" ", Trailers.Select(pair => $"{pair.Key}={pair.Value}"));
}

// Sends its bytes and then nothing: neither data nor the end of the stream.
internal sealed class HeldContent(byte[] first) : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(first, cancellationToken);
        await stream.FlushAsync(cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(8), cancellationToken);
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}
