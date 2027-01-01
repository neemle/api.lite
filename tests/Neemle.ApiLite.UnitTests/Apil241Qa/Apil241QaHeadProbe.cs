using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ProtocolStartupFixture;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
public sealed class Apil241QaHeadProbe
{
    private const string File_ = "head.txt";
    private const string Init =
        """{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"p","version":"1"}}""";

    private static readonly AuthSurface[] Surfaces = [AuthSurface.Grpc, AuthSurface.Soap, AuthSurface.WebSocket];
    private static readonly ApiLiteRequirement Guard = new(typeof(IAuthenticator), "Orders.Get");

    private static ApiLiteModule Rest(Action<IEndpointRouteBuilder> map, params ApiLiteRequirement[] needs) =>
        new("RestAsm", map, "\"/p\":{}", "\"S\":{}", needs);

    private static async Task<LoopbackMcpHost?> Host(
        string name, Action<ApiLiteOptions> options, bool authenticator, ApiLiteModule rest,
        ApiLiteMcpHostRegistration? mcp, params ApiLiteProtocolModule[] protocols)
    {
        try
        {
            var host = await LoopbackMcpHost.StartAsync(
                services =>
                {
                    services.AddApiLite(options);
                    if (authenticator) services.AddSingleton<IAuthenticator, QaKit.HeaderAuthenticator>();
                },
                app => ProtocolsAlone(() =>
                {
                    ApiLiteRegistry.Register(rest);
                    if (mcp is not null) ApiLiteRegistry.RegisterMcpHost(mcp);
                    foreach (var protocol in protocols) ApiLiteRegistry.RegisterProtocol(protocol);
                    app.MapApiLite();
                }));
            QaKit.Out(File_, name, "<started>");
            return host;
        }
        catch (InvalidOperationException stopped)
        {
            QaKit.Out(File_, name, "STOPPED: " + stopped.Message);
            return null;
        }
    }

    private static async Task Ask(HttpClient client, string name, HttpRequestMessage request) =>
        QaKit.Out(File_, name, await QaKit.Dump(client, request));

    [Fact]
    public async Task One_refusal_per_surface_on_a_real_host()
    {
        foreach (var surface in Surfaces)
        {
            var module = Module(surface, "ProtocolAsm", [Guard]);
            await using var bare = await Host($"ac1-{surface}-nothing", _ => { }, false, Rest(_ => { }), null, module);
            await using var none = await Host(
                $"ac1-{surface}-none", o => o.Auth.On(surface).None(), true, Rest(_ => { }), null, module);
            await using var declined = await Host(
                $"ac1-{surface}-declined", o => o.Auth.Rest.Use(new QaKit.TokenProvider("r", "x")), true,
                Rest(_ => { }), null, module);
        }
    }

    [Fact]
    public async Task The_off_switch()
    {
        await using var bad = await Host(
            "off-grpc-disabled-bad-provider-name",
            o =>
            {
                o.Grpc.Enabled = false;
                o.Auth.Grpc.Use(new QaKit.TokenProvider("a b", "x"));
            },
            false, Rest(_ => { }), null, Module(AuthSurface.Grpc, "ProtocolAsm", [Guard]));
        await using var duplicate = await Host(
            "off-soap-disabled-duplicate",
            o =>
            {
                o.Soap.Enabled = false;
                o.Auth.Soap.Use(new QaKit.TokenProvider("a", "x"));
                o.Auth.Soap.Use(new QaKit.TokenProvider("a", "y"));
            },
            false, Rest(_ => { }), null, Module(AuthSurface.Soap, "ProtocolAsm", [Guard]));
        var schemes = new ApiLiteRequirement(typeof(IAuthenticator), "Orders.Get") { Schemes = "nope" };
        await using var host = await Host(
            "off-grpc-disabled-protected-scheme-service",
            o =>
            {
                o.Grpc.Enabled = false;
                o.Auth.Grpc.None();
            },
            false, Rest(_ => { }), null, Module(
                AuthSurface.Grpc, "ProtocolAsm", [Guard, schemes, new(typeof(IAuthorizer), "Orders.Get")],
                ["/shop.Orders"], m => m.Endpoints.MapPost("/shop.Orders/Get", () => "answer")));
        using var client = host!.Client(100);
        await Ask(client, "off-grpc-route", new(HttpMethod.Post, "/shop.Orders/Get"));
    }

    private static ApiLiteProtocolModule Soap(string service) => new()
    {
        Assembly = "SoapAsm",
        Surface = AuthSurface.Soap,
        Enabled = o => o.Soap.Enabled,
        Paths = o => [o.Soap.Path + "/" + service],
        Map = m =>
        {
            m.Endpoints.MapPost(m.Options.Soap.Path + "/" + service, () => "soap-post");
            m.Endpoints.MapGet(m.Options.Soap.Path + "/" + service, () => "soap-wsdl");
        },
        Requires = [],
    };

    [Fact]
    public async Task A_protocol_path_on_a_route_of_rest_or_mcp()
    {
        var rest = Rest(e =>
        {
            e.MapPost("/api/orders", () => "rest-post");
            e.MapGet("/api/orders", () => "rest-list");
        });
        await using var onRest = await Host(
            "clash-soap-path-on-rest-prefix", o => o.Soap.Path = "/api", false, rest, null, Soap("Orders"));
        if (onRest is not null)
        {
            using var client = onRest.Client(100);
            await Ask(client, "clash-rest-POST", new(HttpMethod.Post, "/api/orders"));
            await Ask(client, "clash-rest-GET", QaKit.Get("/api/orders"));
            await Ask(client, "clash-soap-wsdl-GET", QaKit.Get("/api/Orders?wsdl"));
        }

        var socket = Module(
            AuthSurface.WebSocket, "SocketAsm", paths: ["/mcp"], map: m => m.Endpoints.Map("/mcp", () => "socket"));
        await using var onMcp = await Host(
            "clash-any-method-path-on-mcp", _ => { }, false, Rest(_ => { }), QaKit.Who(), socket);
        if (onMcp is not null)
        {
            using var client = onMcp.Client(100);
            await Ask(client, "clash-mcp-POST", QaKit.Rpc("/mcp", "tools/call", """{"name":"t.who"}"""));
            await Ask(client, "clash-mcp-GET", QaKit.Get("/mcp"));
        }
    }

    private static ApiLiteProtocolModule Guarded(AuthSurface surface) => Module(
        surface, "ProtocolAsm", [Guard],
        map: m =>
        {
            var auth = new ProtocolAuthentication(surface, m.Authentication);
            m.Endpoints.MapGet("/wire", async (HttpContext ctx) =>
                await auth.RequireAsync(ctx, null) is { } refused
                    ? Results.Text(refused.Status.ToString(), statusCode: 401)
                    : Results.Text("served"));
        });

    private static async Task Walk(string name, Action<ApiLiteOptions> options, bool authenticator, AuthSurface at)
    {
        await using var host = await Host(name, options, authenticator, Rest(_ => { }), null, Guarded(at));
        if (host is null) return;
        using var client = host.Client(100);
        await Ask(client, name + "-anonymous", QaKit.Get("/wire"));
        await Ask(client, name + "-x-user", QaKit.Get("/wire", user: "ann"));
        await Ask(client, name + "-own-token", QaKit.Get("/wire", bearer: "own"));
        await Ask(client, name + "-rest-token", QaKit.Get("/wire", bearer: "rest"));
    }

    [Fact]
    public async Task The_mappings_providers_authenticate_on_the_surface()
    {
        foreach (var surface in Surfaces)
        {
            await Walk($"auth-{surface}-own", o =>
            {
                o.ResponseHeaders["X-Host-Tag"] = "a";
                o.Auth.Rest.Use(new QaKit.TokenProvider("r", "rest"));
                o.Auth.On(surface).Use(new QaKit.TokenProvider("p", "own"));
            }, true, surface);
            await Walk($"auth-{surface}-legacy", _ => { }, true, surface);
            await Walk($"auth-{surface}-shared",
                o => o.Auth.Use(new QaKit.TokenProvider("p", "own")), true, surface);
        }
    }

    private static void MapWire(ProtocolMapping m)
    {
        m.Endpoints.MapGroup("/group").MapGet("/inner", () => "inner");
        m.Endpoints.MapFallback("/fall/{**rest}", () => "fallback");
        m.Endpoints.MapGet("/own-header", (HttpContext ctx) =>
        {
            ctx.Response.Headers["X-Host-Tag"] = "protocol";
            return "own";
        });
        m.Endpoints.MapGet("/throws", string () => throw new InvalidOperationException("boom"));
        var pipeline = m.Endpoints.CreateApplicationBuilder();
        pipeline.UseWebSockets();
        pipeline.Run(async ctx =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = 400;
                return;
            }

            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, ctx.RequestAborted);
        });
        m.Endpoints.Map("/socket", pipeline.Build());
    }

    [Fact]
    public async Task Headers_on_protocol_routes_of_every_shape()
    {
        var module = Module(AuthSurface.Grpc, "ProtocolAsm", map: MapWire);
        await using var host = await Host(
            "headers", o => o.ResponseHeaders["X-Host-Tag"] = "a", false,
            Rest(e => e.MapGet("/rest-throws", string () => throw new InvalidOperationException("boom"))), null,
            module);
        using var client = host!.Client(100);
        string[] paths = ["/group/inner", "/fall/x/y", "/own-header", "/throws", "/rest-throws", "/socket"];
        foreach (var path in paths) await Ask(client, "headers " + path, QaKit.Get(path));
        using var socket = new ClientWebSocket();
        socket.Options.CollectHttpResponseDetails = true;
        var uri = new UriBuilder(host!.BaseAddress) { Scheme = "ws", Path = "/socket" }.Uri;
        await socket.ConnectAsync(uri, CancellationToken.None);
        var tag = socket.HttpResponseHeaders!.TryGetValue("X-Host-Tag", out var values)
            ? string.Join(",", values)
            : "<absent>";
        QaKit.Out(File_, "headers websocket-handshake", $"{(int)socket.HttpStatusCode} X-Host-Tag={tag}");
    }

    [Fact]
    public async Task Anonymous_mcp_post_with_only_a_new_surface()
    {
        var tool = new ApiLiteRequirement(typeof(IAuthenticator), "T.Who");
        foreach (var surface in Surfaces)
        {
            Action<ApiLiteOptions> only = o => o.Auth.On(surface).Use(new QaKit.TokenProvider("p", "own"));
            await using var closed = await Host(
                $"mcp-{surface}-protected-tool", only, true, Rest(_ => { }), QaKit.Who(tool));
            await using var action = await Host($"mcp-{surface}-protected-action", only, true, Rest(_ => { }, Guard),
                QaKit.Who());
            await using var open = await Host($"mcp-{surface}-public-tool", only, true, Rest(_ => { }), QaKit.Who());
            if (open is null) continue;
            using var client = open.Client(100);
            await Ask(client, $"mcp-{surface}-init", QaKit.Rpc("/mcp", "initialize", Init));
            await Ask(client, $"mcp-{surface}-anonymous-call",
                QaKit.Rpc("/mcp", "tools/call", """{"name":"t.who"}"""));
            await Ask(client, $"mcp-{surface}-x-user-call",
                QaKit.Rpc("/mcp", "tools/call", """{"name":"t.who"}""", "ann"));
        }
    }
}
