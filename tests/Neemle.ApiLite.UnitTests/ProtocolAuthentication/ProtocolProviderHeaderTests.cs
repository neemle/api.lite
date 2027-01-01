using Microsoft.AspNetCore.Http;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-272 AC1: providers that write the challenge header themselves. A list walked after the check before the
// operation is known gets what its own providers do, as on REST: nothing another list's provider wrote, and nothing
// lost.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolProviderHeaderTests
{
    private const string Application = "AppScheme realm=\"login\"";

    private const string Header = "WWW-Authenticate";

    public static TheoryData<string, string?> Rows
    {
        get
        {
            var rows = new TheoryData<string, string?>();
            foreach (var style in new[] { "appends", "assigns", "joins" })
            {
                rows.Add(style, null);
                rows.Add(style, Application);
            }

            return rows;
        }
    }

    [Theory(DisplayName = "[SEC][APIL-272 AC1] the header of each list after an accepted check is REST's")]
    [MemberData(nameof(Rows))]
    public async Task Each_list_gets_its_own_providers_header(string style, string? application)
    {
        var host = ProtocolAuthHost.Start(o =>
        {
            o.Auth.Use(new Writer("a", style));
            o.Auth.Use(new Writer("b", style));
            o.Auth.Use(new HeaderProvider("c"));
        });
        foreach (var list in new[] { "a", "b", "a,b" })
        {
            var rest = host.Context(Prepare(application));
            await host.RestAsync(list, rest);
            var context = host.Context(Prepare(application));
            var check = host.On(AuthSurface.Soap);

            Assert.Null(await check.CheckAsync(context, ["a,b", "c"]));
            Assert.Equal(application ?? "", context.Response.Headers.WWWAuthenticate.ToString());
            Assert.NotNull(await check.RequireAsync(context, list));

            Assert.Equal(
                rest.Response.Headers.WWWAuthenticate.ToString(),
                context.Response.Headers.WWWAuthenticate.ToString());
        }
    }

    // What these do depends on what the header holds, which another writer changes; alone, each is answered as on REST.
    // "prefixes" and "wraps" replace the header with one that holds the header they were shown, which is where the
    // walk's own mark would stay if it were not taken out.
    [Theory(DisplayName = "[SEC][APIL-272 AC1] the one provider that writes only where there is no header, removes it "
        + "or writes around it, does so as on REST, before the operation is known and after")]
    [InlineData("fills", null)]
    [InlineData("fills", Application)]
    [InlineData("removes", null)]
    [InlineData("removes", Application)]
    [InlineData("prefixes", Application)]
    [InlineData("wraps", Application)]
    public async Task A_lone_writer_is_rests(string style, string? application)
    {
        var host = ProtocolAuthHost.Start(o => o.Auth.Use(new Writer("a", style)));
        var rest = host.Context(Prepare(application));
        await host.RestAsync("a", rest);
        var unknown = host.Context(Prepare(application));
        var known = host.Context(Prepare(application));

        Assert.NotNull(await host.On(AuthSurface.Soap).CheckAsync(unknown, ["a"]));
        Assert.NotNull(await host.On(AuthSurface.Soap).RequireAsync(known, "a"));

        var expected = rest.Response.Headers.WWWAuthenticate.ToString();
        Assert.Equal(expected, unknown.Response.Headers.WWWAuthenticate.ToString());
        Assert.Equal(expected, known.Response.Headers.WWWAuthenticate.ToString());
    }

    private static Action<HttpContext> Prepare(string? application) => context =>
    {
        context.Request.Headers[HeaderProvider.Header] = "c";
        if (application is not null) context.Response.Headers.WWWAuthenticate = application;
    };

    // Passes every request on, after doing to the header what its style says.
    private sealed class Writer(string name, string style) : IAuthenticationProvider
    {
        private readonly string own = name.ToUpperInvariant() + " realm=\"" + name + "\"";

        public string Name => name;

        public AuthSchemeDescriptor Descriptor { get; } = new(name, OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
        {
            Write(context.Response.Headers);
            return Task.FromResult(AuthResult.Anonymous());
        }

        private void Write(IHeaderDictionary headers)
        {
            if (style == "appends") headers.Append(Header, own);
            if (style == "assigns") headers.WWWAuthenticate = own;
            if (style == "joins") headers.AppendCommaSeparatedValues(Header, own);
            if (style == "fills") headers.TryAdd(Header, own);
            if (style == "removes") headers.Remove(Header);
            if (style == "prefixes") headers.WWWAuthenticate = own + "," + headers.WWWAuthenticate;
            if (style == "wraps") headers.WWWAuthenticate = own + "," + headers.WWWAuthenticate + "," + own;
        }
    }
}
