// APIL-272 review provenance: pass FULL, round 1. The source below is as proposed.
using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
public sealed class ProtocolRobustnessReviewTests
{
    [Fact]
    public async Task Cancellation_after_check_does_not_reuse_an_authenticated_answer()
    {
        var provider = new HeaderProvider("a");
        var host = ProtocolAuthHost.Start(o => o.Auth.Use(provider));
        var check = host.On(AuthSurface.Soap);
        using var aborted = new CancellationTokenSource();

        var protocol = host.Context(c =>
        {
            c.Request.Headers[HeaderProvider.Header] = "a";
            c.RequestAborted = aborted.Token;
        });

        Assert.Null(await check.CheckAsync(protocol, ["a"]));
        aborted.Cancel();

        var rest = host.Context(c =>
        {
            c.Request.Headers[HeaderProvider.Header] = "a";
            c.RequestAborted = aborted.Token;
        });
        await host.RestAsync("a", rest);

        Assert.Equal(StatusCodes.Status401Unauthorized, rest.Response.StatusCode);
        Assert.NotNull(await check.RequireAsync(protocol, "a"));
        Assert.Null(ChainStash.Read(protocol)?.Principal);
    }

    [Fact]
    public async Task A_later_lists_header_does_not_replace_the_first_lists_refusal()
    {
        var first = new HeaderProvider("a", advertised: true);
        var second = new HeaderWritingProvider();
        var host = ProtocolAuthHost.Start(o =>
        {
            o.Auth.Use(first);
            o.Auth.Use(second);
        });

        var rest = host.Context();
        await host.RestAsync("a", rest);

        var protocol = host.Context();
        var refusal = await host.On(AuthSurface.Soap).CheckAsync(protocol, ["a", "b"]);

        Assert.NotNull(refusal);
        Assert.Equal(StatusCodes.Status401Unauthorized, rest.Response.StatusCode);
        Assert.Equal(
            rest.Response.Headers.WWWAuthenticate.ToString(),
            protocol.Response.Headers.WWWAuthenticate.ToString());
    }

    private sealed class HeaderWritingProvider : IAuthenticationProvider
    {
        public string Name => "b";

        public AuthSchemeDescriptor Descriptor { get; } =
            new("b", OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(
            HttpContext context, CancellationToken cancellationToken)
        {
            context.Response.Headers.WWWAuthenticate = "Other realm=\"second\"";
            return Task.FromResult(AuthResult.Anonymous());
        }
    }
}
