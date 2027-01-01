using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

internal static class QaKit
{
    internal static void Out(string file, string name, string text) => File.AppendAllText(
        Path.Combine(Environment.GetEnvironmentVariable("QA_DIR") ?? ".", file),
        $"QA|{name}|{text.Replace("\r", "").Replace("\n", "\\n")}\n");

    internal sealed class HeaderAuthenticator : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) =>
            ctx.Request.Headers.TryGetValue("X-User", out var user) ? user.ToString() : null;
    }

    internal sealed class TokenProvider(string name, string token) : IAuthenticationProvider
    {
        public string Name { get; } = name;

        public AuthSchemeDescriptor Descriptor { get; } = new("stub", OpenApiSecuritySchemeObject.Http("bearer"));

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
            Task.FromResult(context.Request.Headers.Authorization.ToString() == "Bearer " + token
                ? AuthResult.Authenticated(new AuthPrincipal("u-" + Name, Name, CredentialKind.Pat))
                : AuthResult.Anonymous());
    }

    internal sealed class WhoHost : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => [new("t.who", "who", [])];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments) =>
            Task.FromResult(McpWire.ToolText(id, caller.UserId ?? "anonymous"));
    }

    internal static ApiLiteMcpHostRegistration Who(params ApiLiteRequirement[] needs) =>
        new("McpAsm", "Host", _ => new WhoHost(), needs);

    internal static ApiLiteModule Items(params ApiLiteRequirement[] needs) => new(
        "RestAsm",
        e =>
        {
            e.MapGet("/items", () => Results.Text("[1]", "application/json"));
            e.MapPost("/items", () => "made");
        },
        "\"/items\":{\"get\":{}}", "\"S\":{}", needs);

    internal static async Task<string> Dump(HttpClient client, HttpRequestMessage request)
    {
        using var response = await client.SendAsync(request);
        var headers = response.Headers.Concat(response.Content.Headers)
            .Where(h => h.Key != "Date")
            .OrderBy(h => h.Key, StringComparer.Ordinal)
            .Select(h => h.Key + "=" + string.Join(",", h.Value));
        var body = await response.Content.ReadAsStringAsync();
        return $"{(int)response.StatusCode} [{string.Join("; ", headers)}] {body}";
    }

    internal static HttpRequestMessage Rpc(string path, string method, string parameters, string? user = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(
                $$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}","params":{{parameters}}}""",
                Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Accept", "application/json, text/event-stream");
        if (user is not null) request.Headers.Add("X-User", user);
        return request;
    }

    internal static HttpRequestMessage Get(string path, string? user = null, string? bearer = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (user is not null) request.Headers.Add("X-User", user);
        if (bearer is not null) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bearer);
        return request;
    }
}

[Collection("ApiLiteRegistry")]
public sealed class Apil241QaBaselineProbe
{
    private const string File_ = "baseline.txt";

    private static readonly ApiLiteRequirement Auth = new(typeof(IAuthenticator), "Items.Get");
    private static readonly ApiLiteRequirement Tool = new(typeof(IAuthenticator), "T.Who");
    private static readonly ApiLiteRequirement Authorizer = new(typeof(IAuthorizer), "Items.Get");

    private static void Start(
        string name, Action<ApiLiteOptions> options, Type[] registered, ApiLiteModule[] modules,
        ApiLiteMcpHostRegistration[] hosts)
    {
        var text = "<started>";
        try
        {
            var routes = Build(options, registered);
            RegistryAlone.Run(() =>
            {
                foreach (var module in modules) ApiLiteRegistry.Register(module);
                foreach (var host in hosts) ApiLiteRegistry.RegisterMcpHost(host);
                routes.MapApiLite();
                text = "<started> " + string.Join(",", routes.DataSources.SelectMany(s => s.Endpoints)
                    .OfType<RouteEndpoint>().Select(e => e.RoutePattern.RawText!).Order(StringComparer.Ordinal));
            });
        }
        catch (Exception stopped)
        {
            text = stopped.GetType().Name + ": " + stopped.Message;
        }

        QaKit.Out(File_, name, text);
    }

    [Fact]
    public void Start_up_messages()
    {
        var items = QaKit.Items(Auth);
        var open = QaKit.Items();
        Type[] none = [];
        Type[] legacy = [typeof(IAuthenticator)];
        try
        {
            new Routes(new ServiceCollection().BuildServiceProvider()).MapApiLite();
        }
        catch (InvalidOperationException stopped)
        {
            QaKit.Out(File_, "no-add", stopped.Message);
        }

        Start("no-modules", _ => { }, none, [], []);
        Start("two-hosts", _ => { }, none, [], [QaKit.Who(), new("Other", "Host2", _ => new QaKit.WhoHost(), [])]);
        Start("rest-missing", _ => { }, none, [items], []);
        Start("mcp-missing", _ => { }, none, [open], [QaKit.Who(Tool)]);
        Start("both-missing-with-authorizer", _ => { }, none, [QaKit.Items(Auth, Authorizer)], [QaKit.Who(Tool)]);
        Start("rest-none", o => o.Auth.Rest.None(), legacy, [items], []);
        Start("mcp-none", o => o.Auth.Mcp.None(), legacy, [open], [QaKit.Who(Tool)]);
        Start("declined-mcp", o => o.Auth.Rest.Use(new QaKit.TokenProvider("r", "x")), legacy, [items],
            [QaKit.Who(Tool)]);
        Start("only-grpc-configured-rest-protected", o => o.Auth.Grpc.Use(new QaKit.TokenProvider("g", "x")), legacy,
            [items], [QaKit.Who()]);
        Start("only-soap-configured-mcp-protected", o => o.Auth.Soap.Use(new QaKit.TokenProvider("s", "x")), legacy,
            [open], [QaKit.Who(Tool)]);
        Start("only-ws-configured-no-authenticator", o => o.Auth.WebSocket.Use(new QaKit.TokenProvider("w", "x")),
            none, [items], []);
        Start("legacy-starts", _ => { }, legacy, [items], [QaKit.Who(Tool)]);
        Start("bad-name", o => o.Auth.Use(new QaKit.TokenProvider("a b", "x")), none, [items], []);
        Start("duplicate", o => o.Auth.Use(new QaKit.TokenProvider("a", "x")).Use(new QaKit.TokenProvider("a", "y")),
            none, [items], []);
        Start("resource-server-on-rest",
            o => o.Auth.Rest.Use(new QaKit.TokenProvider("a", "x"), p => p.AsResourceServer()), none, [items], []);
        Start("timeout", o =>
        {
            o.Auth.ProviderTimeout = TimeSpan.Zero;
            o.Auth.Rest.None();
        }, none, [items], []);
        Start("scheme", o => o.Auth.Use(new QaKit.TokenProvider("a", "x")), none,
            [QaKit.Items(Auth, new ApiLiteRequirement(typeof(IAuthenticator), "Items.Del") { Schemes = "nope,a b" })],
            []);
        Start("reserved-header", o => o.ResponseHeaders["Content-Type"] = "x", legacy, [items], []);
        Start("missing-and-bad-provider", o => o.Auth.Use(new QaKit.TokenProvider("a b", "x")), none,
            [QaKit.Items(Auth, Authorizer)], []);
        Start("grpc-bad-name-no-protocol", o => o.Auth.Grpc.Use(new QaKit.TokenProvider("a b", "x")), none,
            [open], []);
        Start("soap-duplicate-no-protocol", o =>
        {
            o.Auth.Soap.Use(new QaKit.TokenProvider("a", "x"));
            o.Auth.Soap.Use(new QaKit.TokenProvider("a", "y"));
        }, none, [open], []);
    }

    private static async Task Serve(string label, Action<ApiLiteOptions> configure)
    {
        await using var host = await LoopbackMcpHost.StartAsync(
            services =>
            {
                services.AddApiLite(configure);
                services.AddSingleton<IAuthenticator, QaKit.HeaderAuthenticator>();
            },
            app => RegistryAlone.Run(() =>
            {
                ApiLiteRegistry.Register(QaKit.Items(Auth));
                ApiLiteRegistry.RegisterMcpHost(QaKit.Who(Tool));
                app.MapApiLite();
            }));
        using var client = host.Client(100);
        const string init = """{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"p","version":"1"}}""";
        HttpRequestMessage[] requests =
        [
            QaKit.Get("/openapi.json"), QaKit.Get("/items"), QaKit.Get("/items", user: "ann"),
            new(HttpMethod.Post, "/items"), new(HttpMethod.Delete, "/items"), QaKit.Get("/mcp"),
            QaKit.Rpc("/mcp", "initialize", init), QaKit.Rpc("/mcp", "initialize", init, "ann"),
            QaKit.Rpc("/mcp", "tools/list", "{}"), QaKit.Rpc("/mcp", "tools/list", "{}", "ann"),
            QaKit.Rpc("/mcp", "tools/call", """{"name":"t.who"}"""),
            QaKit.Rpc("/mcp", "tools/call", """{"name":"t.who"}""", "ann"),
            QaKit.Rpc("/mcp", "nope", "{}", "ann"), QaKit.Get("/.well-known/oauth-protected-resource"),
            QaKit.Get("/nothing"),
        ];
        var at = 0;
        foreach (var request in requests)
        {
            var line = await QaKit.Dump(client, request);
            QaKit.Out(File_, $"{label}-{at++:00} {request.Method} {request.RequestUri!.OriginalString}",
                line.Replace(host.BaseAddress.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "PORT"));
        }
    }

    [Fact]
    public async Task Served_bytes()
    {
        await Serve("legacy", o => o.ResponseHeaders["X-Host-Tag"] = "a");
        await Serve("providers", o =>
        {
            o.Title = "T";
            o.Auth.Use(new QaKit.TokenProvider("a", "x"));
        });
    }
}
