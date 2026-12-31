// APIL-272 review provenance: pass FULL, round 1. The source below is as proposed.
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
public sealed class ProtocolSpeedReviewTests
{
    [Fact]
    public async Task Repeated_checks_reuse_provider_answers()
    {
        var a = new FakeAuthenticationProvider("a", FakeAuthStep.Anonymous());
        var b = new HeaderProvider("b");
        var host = ProtocolAuthHost.Start(o =>
        {
            o.Auth.Use(a);
            o.Auth.Use(b);
        });
        var check = host.On(AuthSurface.Soap);
        var context = host.Context(c => c.Request.Headers[HeaderProvider.Header] = "b");

        Assert.Null(await check.CheckAsync(context, ["a", "a", "b"]));
        Assert.Null(await check.CheckAsync(context, ["a", "b"]));
        Assert.Null(await check.RequireAsync(context, "b"));

        Assert.Equal(1, a.Calls);
        Assert.Equal(1, b.Calls);
    }
}
