using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-272 QA probes: providers that write their own challenge header, where the kept header of one walk is given again
// in another walk.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolHeaderProbeQaTests
{
    [Fact(DisplayName = "[APIL-272 QA probe] two providers that append a header each: the later list")]
    public Task Appended_headers() => Probe("A realm=\"a\"", "B realm=\"b\"", append: true);

    [Fact(DisplayName = "[APIL-272 QA probe] two providers that set the same header: the later list")]
    public Task Equal_headers() => Probe("Shared realm=\"s\"", "Shared realm=\"s\"", append: false);

    private static async Task Probe(string first, string second, bool append)
    {
        var host = ProtocolAuthHost.Start(o =>
        {
            o.Auth.Use(new Writer("a", first, append));
            o.Auth.Use(new Writer("b", second, append));
            o.Auth.Use(new HeaderProvider("c"));
        });
        var rest = host.Context(Present);
        await host.RestAsync("b", rest);
        var context = host.Context(Present);
        var check = host.On(AuthSurface.Soap);

        Assert.Null(await check.CheckAsync(context, ["a,b", "c"]));
        Assert.NotNull(await check.RequireAsync(context, "b"));

        Assert.Equal(
            rest.Response.Headers.WWWAuthenticate.ToString(), context.Response.Headers.WWWAuthenticate.ToString());
    }

    private static void Present(HttpContext context) => context.Request.Headers[HeaderProvider.Header] = "c";

    private sealed class Writer(string name, string header, bool append) : IAuthenticationProvider
    {
        public string Name => name;

        public AuthSchemeDescriptor Descriptor { get; } = new(name, OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
        {
            if (append) context.Response.Headers.Append("WWW-Authenticate", header);
            else context.Response.Headers.WWWAuthenticate = header;
            return Task.FromResult(AuthResult.Anonymous());
        }
    }
}
