using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

// APIL-272 QA: every ordered choice of the service's scheme lists before the operation is known, then every operation
// of that choice, against REST asked with the same providers and the same request.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class ProtocolParitySweepQaTests
{
    private const string Header = "X-Cred";

    private const string Application = "AppScheme realm=\"login\"";

    private static readonly AuthSurface[] Surfaces = [AuthSurface.Grpc, AuthSurface.Soap, AuthSurface.WebSocket];

    // case: credential, what "a" does, what "b" does, whether the application wrote a header before.
    private static readonly Dictionary<string, (string? Credential, Mode A, Mode B, bool App)> Cases = new()
    {
        ["none"] = (null, Mode.Normal, Mode.Normal, false),
        ["cred a"] = ("a", Mode.Normal, Mode.Normal, false),
        ["cred b"] = ("b", Mode.Normal, Mode.Normal, false),
        ["cred unknown"] = ("z", Mode.Normal, Mode.Normal, false),
        ["a rejects"] = ("b", Mode.Rejects, Mode.Normal, false),
        ["a challenges"] = ("b", Mode.Challenges, Mode.Normal, false),
        ["a throws"] = ("b", Mode.Throws, Mode.Normal, false),
        ["a other scheme"] = ("a", Mode.OtherScheme, Mode.Normal, false),
        ["b rejects"] = ("a", Mode.Normal, Mode.Rejects, false),
        ["b rejects, none"] = (null, Mode.Normal, Mode.Rejects, false),
        ["b challenges"] = (null, Mode.Normal, Mode.Challenges, false),
        ["b throws"] = ("a", Mode.Normal, Mode.Throws, false),
        ["b other scheme"] = ("b", Mode.Normal, Mode.OtherScheme, false),
        ["a writes"] = (null, Mode.Writes, Mode.Normal, false),
        ["b writes"] = (null, Mode.Normal, Mode.Writes, false),
        ["a writes, fails"] = ("b", Mode.WritesFails, Mode.Normal, false),
        ["b writes, fails"] = (null, Mode.Normal, Mode.WritesFails, false),
        ["a writes, b writes fails"] = (null, Mode.Writes, Mode.WritesFails, false),
        ["a writes, b accepts"] = ("b", Mode.Writes, Mode.Normal, false),
        ["app header"] = (null, Mode.Normal, Mode.Normal, true),
        ["app header, cred a"] = ("a", Mode.Normal, Mode.Normal, true),
        ["app header, b rejects"] = (null, Mode.Normal, Mode.Rejects, true),
        ["app header, a writes"] = (null, Mode.Writes, Mode.Normal, true),
    };

    private enum Mode
    {
        Normal,
        Rejects,
        Challenges,
        Throws,
        OtherScheme,
        Writes,
        WritesFails,
    }

    public static TheoryData<AuthSurface, string> Rows
    {
        get
        {
            var rows = new TheoryData<AuthSurface, string>();
            foreach (var surface in Surfaces)
            {
                foreach (var how in Cases.Keys) rows.Add(surface, how);
            }

            return rows;
        }
    }

    [Theory(DisplayName = "[SEC][APIL-272 QA] sweep: lists before the operation, then the operation, equal REST")]
    [MemberData(nameof(Rows))]
    public async Task The_sweep_equals_rest(AuthSurface surface, string how)
    {
        var (credential, modeA, modeB, app) = Cases[how];
        var a = new Scripted("a", modeA);
        var b = new Scripted("b", modeB);
        var host = ProtocolAuthHost.Start(o =>
        {
            o.Auth.Use(a);
            o.Auth.Use(b);
        });
        var check = host.On(surface);
        var written = app ? Application : string.Empty;

        DefaultHttpContext Request() => host.Context(context =>
        {
            if (credential is not null) context.Request.Headers[Header] = credential;
            if (app) context.Response.Headers.WWWAuthenticate = Application;
        });

        var rest = new Answer[ProtocolAuthHost.Lists.Count];
        for (var i = 0; i < rest.Length; i++)
        {
            var context = Request();
            await host.RestAsync(ProtocolAuthHost.Lists[i], context);
            rest[i] = new Answer(
                context.Response.StatusCode == StatusCodes.Status401Unauthorized,
                context.Response.Headers.WWWAuthenticate.ToString(),
                ProtocolAuthHost.Body(context));
        }

        var compared = 0;
        foreach (var order in Orders([0, 1, 2, 3]))
        {
            string?[] lists = [.. order.Select(i => ProtocolAuthHost.Lists[i])];
            var where = how + ", lists " + string.Join('|', lists.Select(l => l ?? "*"));
            var accepted = order.Any(i => !rest[i].Refused);

            a.Calls = b.Calls = 0;
            var before = Request();
            var services = before.RequestServices;
            var refusal = await check.CheckAsync(before, lists);

            Assert.True(accepted == (refusal is null), "CheckAsync verdict: " + where);
            Assert.True(a.Calls <= 1 && b.Calls <= 1, "asked twice by CheckAsync: " + where);
            if (refusal is not null)
            {
                Same(rest[order[0]], before, refusal, "CheckAsync " + where);
                compared++;
                continue;
            }

            Assert.Equal(written, before.Response.Headers.WWWAuthenticate.ToString());
            Assert.Null(ChainStash.Read(before));
            Assert.Same(services, before.RequestServices);

            foreach (var operation in order)
            {
                a.Calls = b.Calls = 0;
                var context = Request();
                Assert.Null(await check.CheckAsync(context, lists));
                var answer = await check.RequireAsync(context, ProtocolAuthHost.Lists[operation]);
                var at = "RequireAsync " + (ProtocolAuthHost.Lists[operation] ?? "*") + " after " + where;

                Same(rest[operation], context, answer, at);
                Assert.True(
                    a.Calls <= 1 && b.Calls <= 1,
                    string.Create(CultureInfo.InvariantCulture, $"asked {a.Calls}/{b.Calls}: {at}"));
                compared++;
            }
        }

        Assert.True(compared >= 64);
    }

    [Theory(DisplayName = "[SEC][APIL-272 QA] a helper built before MapApiLite answers as one built after it")]
    [InlineData(AuthSurface.Grpc, "user-7")]
    [InlineData(AuthSurface.Grpc, null)]
    [InlineData(AuthSurface.Soap, "user-7")]
    [InlineData(AuthSurface.Soap, "")]
    [InlineData(AuthSurface.WebSocket, "user-7")]
    [InlineData(AuthSurface.WebSocket, null)]
    public async Task The_construction_order_does_not_matter(AuthSurface surface, string? user)
    {
        var authenticator = new CountingAuthenticator(user);
        ProtocolAuthentication? early = null;
        ProtocolAuthentication? late = null;
        ServiceProvider? services = null;
        var seeded = (Early: -1, Late: -1);
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("QaOrder", Protected("Qa.Action")));
            var collection = new ServiceCollection().AddLogging().AddRouting();
            collection.AddSingleton<IAuthenticator>(authenticator);
            collection.AddApiLite();
            services = collection.BuildServiceProvider();
            var auth = services.GetRequiredService<ApiLiteOptions>().Auth;
            early = new ProtocolAuthentication(surface, auth);
            var first = auth.On(surface).Providers.Count;
            new Routes(services).MapApiLite();
            late = new ProtocolAuthentication(surface, auth);
            seeded = (first, auth.On(surface).Providers.Count);
        });
        Assert.Equal((0, 1), seeded);

        string?[] operations = [null, "bearer", "a", "a,bearer"];
        string?[][] orders = [[null], ["bearer"], ["a"], ["a", null]];
        foreach (var lists in orders)
        {
            foreach (var operation in operations)
            {
                var one = await Run(early!, lists, operation);
                var two = await Run(late!, lists, operation);
                Assert.Equal(two, one);
            }
        }

        async Task<(bool, bool, string, string?, string?, int)> Run(
            ProtocolAuthentication check, string?[] lists, string? operation)
        {
            var asked = authenticator.Count;
            var context = new DefaultHttpContext { RequestServices = services! };
            var before = await check.CheckAsync(context, lists);
            var after = await check.RequireAsync(context, operation);
            var named = context.RequestServices.GetRequiredService<IAuthenticator>().Authenticate(context);
            return (
                before is null, after is null, context.Response.Headers.WWWAuthenticate.ToString(),
                ChainStash.Read(context)?.Principal?.Subject, named, authenticator.Count - asked);
        }
    }

    private static void Same(Answer rest, HttpContext protocol, CallResult? refusal, string where)
    {
        Assert.True(rest.Refused == (refusal is not null), "verdict: " + where);
        var header = protocol.Response.Headers.WWWAuthenticate.ToString();
        Assert.True(rest.Challenge == header, $"header REST [{rest.Challenge}] protocol [{header}]: {where}");
        if (refusal is null) return;
        Assert.Equal(CallStatus.Unauthenticated, refusal.Status);
        Assert.Equal(rest.Body, "{\"error\":\"" + refusal.Text + "\"}");
    }

    private static IEnumerable<int[]> Orders(int[] items)
    {
        foreach (var item in items)
        {
            yield return [item];
            foreach (var rest in Orders([.. items.Where(i => i != item)])) yield return [item, .. rest];
        }
    }

    private sealed record Answer(bool Refused, string Challenge, string Body);

    private sealed class Scripted(string name, Mode mode) : IAuthenticationProvider
    {
        internal int Calls { get; set; }

        public string Name => name;

        public AuthSchemeDescriptor Descriptor { get; } = new(name, OpenApiSecuritySchemeObject.Http("bearer"))
        {
            ResourceMetadata = new ResourceMetadata { ScopesSupported = [name + ".read"] },
        };

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
        {
            Calls++;
            if (mode is Mode.Writes or Mode.WritesFails)
            {
                context.Response.Headers.WWWAuthenticate = "Own realm=\"" + name + "\"";
            }

            var mine = context.Request.Headers[Header].ToString() == name;
            return Task.FromResult(mode switch
            {
                Mode.Rejects or Mode.WritesFails => AuthResult.Failed(),
                Mode.Challenges => AuthResult.Challenge(new AuthChallenge("Bearer") { Realm = name }),
                Mode.Throws => throw new InvalidOperationException("scripted"),
                _ when mine => AuthResult.Authenticated(new AuthPrincipal(
                    "subject", mode == Mode.OtherScheme ? "other" : name, CredentialKind.Bearer)),
                _ => AuthResult.Anonymous(),
            });
        }
    }
}
