using Microsoft.AspNetCore.Http;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EraReadFailureTests
{
    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] a body read that fails with the server's size refusal reaches the caller on "
                          + "every era; it is no 400 -32022")]
    [InlineData(McpEras.Legacy)]
    [InlineData(McpEras.Both)]
    [InlineData(McpEras.Modern)]
    public async Task A_size_refusal_of_the_body_read_is_not_swallowed(McpEras eras)
    {
        var rig = new EraRig();

        var failure = await Record.ExceptionAsync(
            () => rig.RunAsync(eras, null, requestBody: new RefusingStream()));

        var refusal = Assert.IsType<BadHttpRequestException>(failure);
        Assert.Equal(413, refusal.StatusCode);
        Assert.Empty(rig.ServedLog);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] a read failure on a request that carries a modern header reaches the "
                          + "caller too: the modern verdict of the header does not skip it")]
    [InlineData(McpEras.Both)]
    [InlineData(McpEras.Modern)]
    public async Task A_read_failure_reaches_the_caller_under_a_modern_header(McpEras eras)
    {
        var rig = new EraRig();

        var failure = await Record.ExceptionAsync(
            () => rig.RunAsync(
                eras, null, [("MCP-Protocol-Version", ["2026-07-28"]), ("Mcp-Method", ["tools/list"])],
                requestBody: new RefusingStream()));

        Assert.IsType<BadHttpRequestException>(failure);
        Assert.Empty(rig.ServedLog);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] a lone surrogate escape in the meta version is no marker, raises "
                          + "nothing and costs no second parse")]
    [InlineData(McpEras.Legacy)]
    [InlineData(McpEras.Both)]
    [InlineData(McpEras.Modern)]
    public async Task A_lone_surrogate_in_meta_raises_nothing(McpEras eras)
    {
        const string body =
            """{"jsonrpc":"2.0","id":7,"method":"tools/list","params":{"_meta":{"io.modelcontextprotocol/protocolVersion":"\ud800"}}}""";
        var parses = new System.Runtime.CompilerServices.StrongBox<int>();

        var answer = await new EraRig().RunAsync(eras, body, parses: parses);

        if (eras == McpEras.Modern) Assert.Equal(400, answer.Status);
        else Assert.Equal(["legacy:caller-1"], answer.Served);
        Assert.Equal(1, parses.Value);
    }

    private sealed class RefusingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw Refuse();

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            throw Refuse();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private static BadHttpRequestException Refuse() => new("Request body too large.", 413);
    }
}
