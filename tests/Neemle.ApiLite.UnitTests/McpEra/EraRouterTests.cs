using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EraRouterTests
{
    private const string Version = "MCP-Protocol-Version";
    private const string Modern = "2026-07-28";
    private const string ToolsList = """{"jsonrpc":"2.0","id":7,"method":"tools/list"}""";

    [Fact(DisplayName = "[APIL-82] the default era of a host is Legacy; APIL-104 (B8) is the leaf that flips it to Both")]
    public void The_default_era_is_legacy()
    {
        Assert.Equal(McpEras.Legacy, new McpOptions().Eras);
        Assert.Equal(McpEras.Legacy, new ApiLiteOptions().Mcp.Eras);
    }

    [Theory(DisplayName = "[APIL-82] a host chooses Legacy, Modern or Both")]
    [InlineData(McpEras.Legacy)]
    [InlineData(McpEras.Modern)]
    [InlineData(McpEras.Both)]
    public void A_host_chooses_one_of_the_three_eras(McpEras eras)
    {
        var options = new McpOptions { Eras = eras };

        Assert.Equal(eras, options.Eras);
    }

    [Theory(DisplayName = "[APIL-82] no era, and a value that is not an era, are refused")]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(99)]
    [InlineData(-1)]
    public void An_undefined_era_is_refused(int value)
    {
        var options = new McpOptions();

        Assert.Throws<ArgumentOutOfRangeException>(() => options.Eras = (McpEras)value);
        Assert.Equal(McpEras.Legacy, options.Eras);
    }

    [Fact(DisplayName = "[APIL-82] a request with no modern marker is served by the legacy path for the caller "
                        + "authenticated, and no modern handler runs")]
    public async Task A_request_with_no_marker_reaches_the_legacy_path()
    {
        var answer = await new EraRig().RunAsync(McpEras.Both, ToolsList);

        Assert.Equal(200, answer.Status);
        Assert.Equal("legacy-served", answer.Body);
        Assert.Equal(["legacy:caller-1"], answer.Served);
    }

    [Fact(DisplayName = "[APIL-82] a handler registered in the method table is routed to with the method, the raw id, the "
                        + "request document and the caller")]
    public async Task A_registered_handler_is_routed_to()
    {
        var rig = new EraRig();
        var answer = await rig.RunAsync(
            McpEras.Both, """{"jsonrpc":"2.0","id":"req-9","method":"tools/call","params":{"name":"echo"}}""",
            [(Version, [Modern])]);

        Assert.Equal(200, answer.Status);
        GoldenJson.AssertByteExact("""{"spy":"tools/call"}""", answer.Body);
        Assert.Equal(["modern:tools/call:\"req-9\":caller-1"], answer.Served);
    }

    [Theory(DisplayName = "[APIL-82] a modern request for initialize, ping, notifications/initialized or any other "
                          + "unregistered method answers 404 and -32601")]
    [InlineData("initialize")]
    [InlineData("ping")]
    [InlineData("notifications/initialized")]
    [InlineData("resources/list")]
    public async Task An_unregistered_modern_method_answers_404(string method)
    {
        var answer = await new EraRig().RunAsync(
            McpEras.Modern, $$"""{"jsonrpc":"2.0","id":3,"method":"{{method}}"}""", [(Version, [Modern])]);

        Assert.Equal(404, answer.Status);
        GoldenJson.AssertByteExact(
            $$$"""{"jsonrpc":"2.0","id":3,"error":{"code":-32601,"message":"Method not found: {{{method}}}"}}""", answer.Body);
        Assert.Empty(answer.Served);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] a modern request whose method is the empty string cannot carry an Mcp-Method "
                        + "and is refused 400 -32020 naming it, where APIL-82 answered 404 -32601")]
    public async Task A_modern_request_with_an_empty_method_is_refused()
    {
        var answer = await new EraRig().RunAsync(
            McpEras.Modern, """{"jsonrpc":"2.0","id":3,"method":""}""", [(Version, [Modern])]);

        Assert.Equal(400, answer.Status);
        GoldenJson.AssertByteExact(
            """{"jsonrpc":"2.0","id":null,"error":{"code":-32020,"message":"Missing or invalid header: Mcp-Method"}}""", answer.Body);
        Assert.Empty(answer.Served);
    }

    [Fact(DisplayName = "[APIL-82] a modern request with no method, and one whose method is not a string, are answered "
                        + "as the framing answers them")]
    public async Task A_modern_request_without_a_usable_method_is_framed()
    {
        var rig = new EraRig();
        var absent = await rig.RunAsync(
            McpEras.Modern, """{"jsonrpc":"2.0","id":3}""", [(Version, [Modern]), ("Mcp-Method", ["tools/list"])]);
        var numeric = await rig.RunAsync(
            McpEras.Modern, """{"jsonrpc":"2.0","id":3,"method":5}""", [(Version, [Modern]), ("Mcp-Method", ["tools/list"])]);

        Assert.Equal(404, absent.Status);
        Assert.Contains("\"code\":-32601", absent.Body, StringComparison.Ordinal);
        Assert.Equal(200, numeric.Status);
        Assert.Contains("\"code\":-32600", numeric.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-82] a modern notification is accepted with 202 and no body, whether its method is "
                          + "registered or not")]
    [InlineData("tools/list")]
    [InlineData("notifications/initialized")]
    public async Task A_modern_notification_is_accepted(string method)
    {
        var answer = await new EraRig().RunAsync(
            McpEras.Modern, $$"""{"jsonrpc":"2.0","method":"{{method}}"}""", [(Version, [Modern])]);

        Assert.Equal(202, answer.Status);
        Assert.Equal("", answer.Body);
    }

    [Theory(DisplayName = "[APIL-82] a modern request that is not a JSON document or not an object is answered with the "
                          + "legacy framing codes")]
    [InlineData("{", -32700)]
    [InlineData("[]", -32600)]
    public async Task A_malformed_modern_body_is_framed(string body, int code)
    {
        var answer = await new EraRig().RunAsync(
            McpEras.Modern, body, [(Version, [Modern]), ("Mcp-Method", ["tools/list"])]);

        Assert.Equal(200, answer.Status);
        Assert.Contains($"\"code\":{code}", answer.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-82] a handler answers with a stream body that is written to the response")]
    public async Task A_stream_result_is_written_by_its_body()
    {
        var body = new RecordingStreamBody();
        var rig = new EraRig(new Dictionary<string, McpModernHandler>
        {
            ["server/discover"] = _ => Task.FromResult(McpEraResult.Stream(body)),
        });

        var answer = await rig.RunAsync(McpEras.Modern, """{"jsonrpc":"2.0","id":1,"method":"server/discover"}""", [(Version, [Modern])]);

        Assert.Equal(1, body.Writes);
        Assert.Equal("event: message\n\n", answer.Body);
    }

    [Theory(DisplayName = "[APIL-82] an unauthenticated request is refused with 401 on both eras and no handler runs")]
    [InlineData(null)]
    [InlineData(Modern)]
    public async Task An_unauthenticated_request_is_refused(string? version)
    {
        var rig = new EraRig { Authenticate = _ => null };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, version is null ? null : [(Version, [version])]);

        Assert.Equal(401, answer.Status);
        Assert.Empty(answer.Served);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] the version decision comes before authentication: a newer marker from "
                        + "an unauthenticated caller answers -32022")]
    public async Task The_version_decision_precedes_authentication()
    {
        var rig = new EraRig { Authenticate = _ => null };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [(Version, ["2099-01-01"])]);

        Assert.Equal(400, answer.Status);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-82] a meta-borne marker, or no marker on a host without the legacy era, from an "
                        + "unauthenticated caller is refused 401 and the body is not read")]
    public async Task An_unauthenticated_caller_causes_no_body_read()
    {
        var rig = new EraRig { Authenticate = _ => null };
        var meta = new FailingStream();
        var none = new FailingStream();

        var withMeta = await rig.RunAsync(
            McpEras.Both,
            """{"jsonrpc":"2.0","id":7,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28"}}}""",
            requestBody: meta);
        var withNone = await rig.RunAsync(McpEras.Modern, null, requestBody: none);

        Assert.Equal(401, withMeta.Status);
        Assert.Equal(401, withNone.Status);
        Assert.Equal(0, meta.Reads + none.Reads);
    }

    [Theory(DisplayName = "[APIL-82] a request that is not JSON is refused with 415 on both eras after authentication")]
    [InlineData(null)]
    [InlineData(Modern)]
    public async Task A_request_that_is_not_json_is_refused_415(string? version)
    {
        var answer = await new EraRig().RunAsync(
            McpEras.Both, ToolsList, version is null ? null : [(Version, [version])], contentType: "text/plain");

        Assert.Equal(415, answer.Status);
        Assert.Empty(answer.Served);
    }

    [Fact(DisplayName = "[APIL-82] a body that cannot be read while the era is decided is read again, and fails, where "
                        + "the legacy path reads it")]
    public async Task A_body_that_cannot_be_read_is_left_to_the_path_that_reads_it()
    {
        var rig = new EraRig { ReadLegacyBody = true };
        var body = new FailingStream();

        var failure = await Assert.ThrowsAsync<IOException>(() => rig.RunAsync(McpEras.Both, null, requestBody: body));

        Assert.Equal("the body cannot be read", failure.Message);
        Assert.Equal(1, body.Reads);
    }

    [Fact(DisplayName = "[APIL-82] a body read for the era decision is the body the legacy path reads")]
    public async Task The_legacy_path_reads_the_body_the_decision_read()
    {
        var rig = new EraRig { ReadLegacyBody = true };

        var answer = await rig.RunAsync(
            McpEras.Both, """{"jsonrpc":"2.0","id":4,"method":"ping","params":{"_meta":{"x":1}}}""");

        Assert.Equal(["legacy:caller-1:ping"], answer.Served);
    }

    [Fact(DisplayName = "[APIL-82] the method table finds a registered method by its exact name only")]
    public void The_method_table_matches_exact_names()
    {
        var table = new McpModernMethodTable(new Dictionary<string, McpModernHandler>
        {
            ["tools/list"] = _ => Task.FromResult(McpEraResult.Json(200, "{}")),
        });

        Assert.True(table.TryGet("tools/list", out var handler));
        Assert.NotNull(handler);
        Assert.False(table.TryGet("Tools/List", out _));
        Assert.False(table.TryGet(null, out _));
        Assert.False(table.TryGet("", out _));
    }

    [Fact(DisplayName = "[APIL-82] AddApiLite registers the modern method table (tools/list, no initialize), and a "
                        + "table the host registered first is the one used")]
    public void The_services_register_the_method_table_and_keep_the_hosts()
    {
        var own = new McpModernMethodTable(new Dictionary<string, McpModernHandler>());

        using var defaults = new ServiceCollection().AddApiLite().BuildServiceProvider();
        using var replaced = new ServiceCollection().AddSingleton(own).AddApiLite().BuildServiceProvider();

        Assert.True(defaults.GetRequiredService<McpModernMethodTable>().TryGet("tools/list", out _));
        Assert.False(defaults.GetRequiredService<McpModernMethodTable>().TryGet("initialize", out _));
        Assert.Same(own, replaced.GetRequiredService<McpModernMethodTable>());
    }

    [Fact(DisplayName = "[APIL-82] McpEndpoint.cs holds exactly one call into the era router")]
    public void The_endpoint_calls_the_router_once()
    {
        var source = File.ReadAllText(LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Mcp", "McpEndpoint.cs"));

        Assert.Equal(1, Occurrences(source, "McpEraRouter."));
    }

    [Fact(DisplayName = "[APIL-82] no source file of the library names Mcp-Session-Id, so no answer can carry one")]
    public void No_library_source_mints_a_session_id()
    {
        var hits = Directory.EnumerateFiles(Path.Combine(LibraryTree.Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains("Mcp-Session-Id", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        Assert.Empty(hits);
    }

    private static int Occurrences(string text, string needle)
    {
        var count = 0;
        for (var at = text.IndexOf(needle, StringComparison.Ordinal); at >= 0; at = text.IndexOf(needle, at + needle.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private sealed class RecordingStreamBody : IMcpStreamBody
    {
        internal int Writes { get; private set; }

        public async Task WriteAsync(HttpContext context)
        {
            Writes++;
            await context.Response.Body.WriteAsync(Encoding.UTF8.GetBytes("event: message\n\n"));
        }
    }

    private sealed class FailingStream : Stream
    {
        internal int Reads { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw Fail();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw Fail();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private IOException Fail()
        {
            Reads++;
            return new IOException("the body cannot be read");
        }
    }
}
