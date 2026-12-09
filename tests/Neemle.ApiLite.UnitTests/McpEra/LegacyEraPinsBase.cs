using System.Text;
using Xunit;

namespace Neemle.ApiLite.Tests;

public abstract class LegacyEraPinsBase : IAsyncLifetime
{
    private const string Version = "MCP-Protocol-Version";
    private const string ToolsList = """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""";
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize"}""";

    private HttpClient client = null!;

    public static TheoryData<string> OlderOrNotDateVersions { get; } =
    [
        "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05", "1999-12-31", "2026-07-27", "2026-02-30", "2026-7-28",
        "2026-07-28x", "garbage", "", "v2026-07-28", "2026/07/28", new string('a', 8192),
        "0000-00-00",
    ];

    public async Task InitializeAsync()
    {
        var handler = new SocketsHttpHandler { RequestHeaderEncodingSelector = (_, _) => Encoding.UTF8 };
        client = new HttpClient(handler) { BaseAddress = await StartHostAsync(), Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await StopHostAsync();
    }

    protected abstract Task<Uri> StartHostAsync();

    protected abstract Task StopHostAsync();

    [Theory(DisplayName = "[APIL-82] a version header older than the first modern revision, or not a date, is served by "
                          + "the legacy path with the bytes of no header")]
    [MemberData(nameof(OlderOrNotDateVersions))]
    public async Task An_older_or_non_date_version_header_is_served_as_no_header(string version)
    {
        var baseline = await PostAsync(ToolsList);
        var reply = await PostAsync(ToolsList, headers: [(Version, version)]);

        AssertSame(baseline, reply);
        Assert.Equal(200, reply.Status);
    }

    [Fact(DisplayName = "[APIL-82] a repeated version header of older dates is served by the legacy path with the bytes "
                        + "of no header")]
    public async Task A_repeated_older_version_header_is_served_as_no_header()
    {
        var baseline = await PostAsync(ToolsList);
        using var request = Post(ToolsList);
        request.Headers.TryAddWithoutValidation(Version, new[] { "2025-06-18", "2025-03-26" });

        AssertSame(baseline, await Send(request));
    }

    [Theory(DisplayName = "[APIL-82] initialize with an older or non-date version header answers the legacy bytes of "
                          + "initialize with no header")]
    [InlineData("2025-11-25")]
    [InlineData("garbage")]
    [InlineData("")]
    public async Task Initialize_with_an_older_version_header_answers_the_legacy_bytes(string version)
    {
        var baseline = await PostAsync(Initialize);
        var reply = await PostAsync(Initialize, headers: [(Version, version)]);

        AssertSame(baseline, reply);
        Assert.Contains("\"protocolVersion\":\"2025-06-18\"", reply.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-82] a body _meta protocol version that is older, not a date or not a string is served "
                          + "by the legacy path with the bytes of no _meta")]
    [InlineData("\"2025-11-25\"")]
    [InlineData("\"2025-06-18\"")]
    [InlineData("\"garbage\"")]
    [InlineData("\"\"")]
    [InlineData("5")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[\"2026-07-28\"]")]
    public async Task An_older_or_malformed_meta_version_is_served_as_no_meta(string value)
    {
        var baseline = await PostAsync(ToolsList);
        var body = $$$$"""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":{{{{value}}}}}}}""";

        AssertSame(baseline, await PostAsync(body));
    }

    [Theory(DisplayName = "[APIL-82] a _meta that is not an object, params that is not an object and a _meta key of "
                          + "another name are served by the legacy path with the bytes of no _meta")]
    [InlineData("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{"_meta":"2026-07-28"}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":"2026-07-28"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{"_meta":{"protocolVersion":"2026-07-28"}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{"protocolVersion":"2026-07-28"}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":2,"method":"tools/list","_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}""")]
    public async Task A_meta_that_is_not_where_the_protocol_puts_it_is_served_as_no_meta(string body)
    {
        var baseline = await PostAsync(ToolsList);

        AssertSame(baseline, await PostAsync(body));
    }

    [Fact(DisplayName = "[APIL-82] Mcp-Session-Id and Last-Event-ID change no byte of a POST answer, and no answer "
                        + "carries Mcp-Session-Id")]
    public async Task Session_headers_are_ignored_and_never_minted()
    {
        var headers = new (string, string)[] { ("Mcp-Session-Id", "forged-session"), ("Last-Event-ID", "42") };
        foreach (var body in new[] { Initialize, ToolsList })
        {
            var baseline = await PostAsync(body);
            var reply = await PostAsync(body, headers: headers);

            AssertSame(baseline, reply);
            Assert.DoesNotContain(reply.Headers, header => header.StartsWith("Mcp-Session-Id", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Theory(DisplayName = "[APIL-82] Mcp-Session-Id and Last-Event-ID change no byte of the 405 answer to GET and DELETE")]
    [InlineData("GET")]
    [InlineData("DELETE")]
    public async Task Session_headers_change_nothing_of_the_405_answer(string method)
    {
        var baseline = await SendAsync(new HttpMethod(method));
        var reply = await SendAsync(
            new HttpMethod(method), headers: [("Mcp-Session-Id", "forged-session"), ("Last-Event-ID", "42")]);

        AssertSame(baseline, reply);
        Assert.Equal(405, reply.Status);
        Assert.DoesNotContain(reply.Headers, header => header.StartsWith("Mcp-Session-Id", StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertSame(WireReply expected, WireReply actual)
    {
        Assert.Equal(expected.Status, actual.Status);
        Assert.Equal(expected.ContentType, actual.ContentType);
        Assert.Equal(expected.Headers, actual.Headers);
        Assert.Equal(expected.Body, actual.Body);
    }

    private static HttpRequestMessage Post(string body, IEnumerable<(string Name, string Value)>? headers = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in headers ?? []) request.Headers.TryAddWithoutValidation(name, value);
        return request;
    }

    private async Task<WireReply> PostAsync(string body, IEnumerable<(string Name, string Value)>? headers = null)
    {
        using var request = Post(body, headers);
        return await Send(request);
    }

    private async Task<WireReply> SendAsync(HttpMethod method, IEnumerable<(string Name, string Value)>? headers = null)
    {
        using var request = new HttpRequestMessage(method, "/mcp");
        foreach (var (name, value) in headers ?? []) request.Headers.TryAddWithoutValidation(name, value);
        return await Send(request);
    }

    private async Task<WireReply> Send(HttpRequestMessage request)
    {
        using var response = await client.SendAsync(request);
        return await WireReply.ReadAsync(response);
    }
}
