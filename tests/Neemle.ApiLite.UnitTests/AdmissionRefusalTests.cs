using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-27 (OQ-005): when is a refusing admission stage's response "unanswered", and what the helper answers for MCP.
[Trait("Layer", "Unit")]
public sealed class AdmissionRefusalTests
{
    private static DefaultHttpContext Fresh()
    {
        var ctx = new DefaultHttpContext();
        ctx.Response.Body = new MemoryStream();
        return ctx;
    }

    [Fact(DisplayName = "[APIL-27] a response nobody touched is unanswered")]
    public void A_fresh_response_is_unanswered() => Assert.True(AdmissionRefusal.Unanswered(Fresh()));

    [Fact(DisplayName = "[APIL-27][QA-F5] the public helpers refuse a null argument with ArgumentNullException")]
    public async Task The_public_helpers_guard_their_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => AdmissionRefusal.Unanswered(null!));
        Assert.Throws<ArgumentNullException>(() => AdmissionRefusal.McpAnswer(null!, "1"));
        Assert.Throws<ArgumentNullException>(() => AdmissionRefusal.ContextOf(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => McpPermission.AskAsync(null!, "u", "p", []));
        await Assert.ThrowsAsync<ArgumentNullException>(() => McpPermission.AskAsync(new Grants(), "u", "p", null!));
    }

    private sealed class Grants : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? tenantId) => Task.FromResult(true);
    }

    [Fact(DisplayName = "[APIL-27] a header alone does not answer")]
    public void A_header_is_not_an_answer()
    {
        var ctx = Fresh();
        ctx.Response.Headers["Retry-After"] = "5";

        Assert.True(AdmissionRefusal.Unanswered(ctx));
    }

    [Theory(DisplayName = "[APIL-27] a status the stage set is an answer")]
    [InlineData(401)]
    [InlineData(204)]
    [InlineData(429)]
    [InlineData(403)]
    public void A_status_is_an_answer(int status)
    {
        var ctx = Fresh();
        ctx.Response.StatusCode = status;

        Assert.False(AdmissionRefusal.Unanswered(ctx));
    }

    [Fact(DisplayName = "[APIL-27] a Content-Length the stage set is an answer")]
    public void A_content_length_is_an_answer()
    {
        var ctx = Fresh();
        ctx.Response.ContentLength = 0;

        Assert.False(AdmissionRefusal.Unanswered(ctx));
    }

    [Fact(DisplayName = "[APIL-27] bytes in a body that can be inspected are an answer")]
    public void A_written_body_is_an_answer()
    {
        var ctx = Fresh();
        ctx.Response.Body.WriteByte(1);

        Assert.False(AdmissionRefusal.Unanswered(ctx));
    }

    [Fact(DisplayName = "[APIL-27] a response that has started is an answer, and the helper does not throw on it")]
    public void A_started_response_is_an_answer()
    {
        var ctx = Fresh();
        ctx.Features.Set<IHttpResponseFeature>(new Started());

        Assert.False(AdmissionRefusal.Unanswered(ctx));
    }

    [Fact(DisplayName = "[APIL-27] a body that cannot be inspected does not make the helper throw")]
    public void A_body_that_cannot_seek_is_inspected_safely()
    {
        var ctx = Fresh();
        ctx.Response.Body = new Forward();

        Assert.True(AdmissionRefusal.Unanswered(ctx));
    }

    [Fact(DisplayName = "[APIL-27] the MCP answer for an unanswered refusal is the Forbidden tool error, and "
        + "empty for an answered one")]
    public void The_mcp_answer_follows_the_same_rule()
    {
        var wire = AdmissionRefusal.McpAnswer(Fresh(), "7");
        var answered = Fresh();
        answered.Response.StatusCode = 429;

        Assert.Contains("\"text\":\"Forbidden\"", wire, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"forbidden\"", wire, StringComparison.Ordinal);
        Assert.Equal("", AdmissionRefusal.McpAnswer(answered, "7"));
    }

    private sealed class Started : HttpResponseFeature
    {
        public override bool HasStarted => true;
    }

    private sealed class Forward : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) { }
    }
}
