using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-272 QA probe of DEV's stated limit: two providers that assign the challenge header, the second first asked
// alone, then both in one later walk.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolAssignProbeQaTests
{
    [Fact(DisplayName = "[APIL-272 QA probe] two assigning providers, the second first asked over no header")]
    public async Task Assigned_headers()
    {
        var host = ProtocolAuthHost.Start(o =>
        {
            o.Auth.Use(new Writer("a", "A realm=\"a\""));
            o.Auth.Use(new Writer("b", "B realm=\"b\""));
            o.Auth.Use(new HeaderProvider("c"));
        });
        var rest = host.Context(Present);
        await host.RestAsync("a,b", rest);
        var context = host.Context(Present);
        var check = host.On(AuthSurface.Soap);

        Assert.Null(await check.CheckAsync(context, ["b", "c"]));
        Assert.NotNull(await check.RequireAsync(context, "a,b"));

        Assert.Equal(
            rest.Response.Headers.WWWAuthenticate.ToString(), context.Response.Headers.WWWAuthenticate.ToString());
    }

    private static void Present(HttpContext context) => context.Request.Headers[HeaderProvider.Header] = "c";

    private sealed class Writer(string name, string header) : IAuthenticationProvider
    {
        public string Name => name;

        public AuthSchemeDescriptor Descriptor { get; } = new(name, OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
        {
            context.Response.Headers.WWWAuthenticate = header;
            return Task.FromResult(AuthResult.Anonymous());
        }
    }
}
