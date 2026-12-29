// APIL-228 QA (never merge). "/ws" is D6 as written, "/ws-reauth" is named change 1 as the probe implemented it.
// Each case revokes a credential between two messages of one connection, or changes nothing where stated.
// PREDICTIONS, written before the first run:
//   session  : a host whose IAuthenticator reads ISessionFeature still answers the logged-out session, on both paths.
//   feature  : a host whose middleware puts the caller in a request feature still answers the revoked one, on both paths.
//   nohandler: named change 1 as implemented gives no answer at all on a host with no ASP.NET authentication.
//   throwing : a default-scheme handler that throws is refused on /ws and gets no answer on /ws-reauth.
using System.Net;
using System.Net.WebSockets;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Neemle.ApiLite;

ApiLiteRegistry.Register(new ApiLiteModule(
    "probe", Operation.Map, "", "", new ApiLiteRequirement(typeof(IAuthenticator), "the operation of the probe")));

var session = NewHost(9001, services =>
{
    services.AddDistributedMemoryCache();
    services.AddSession();
    services.AddAuthentication();
    services.AddApiLite();
    services.AddSingleton<IAuthenticator, SessionAuthenticator>();
});
session.UseSession();
session.MapGet("/login", (HttpContext context) => { context.Session.SetString("user", Credentials.Subject); return "in"; });
session.MapGet("/logout", (HttpContext context) => { context.Session.Clear(); return "out"; });
Serve(session);

var feature = NewHost(9002, services =>
{
    services.AddAuthentication();
    services.AddApiLite();
    services.AddSingleton<IAuthenticator, FeatureAuthenticator>();
});
feature.Use((context, next) =>
{
    var header = context.Request.Headers.Authorization.ToString();
    if (header.StartsWith("Bearer ", StringComparison.Ordinal) && Credentials.Valid(header["Bearer ".Length..]))
    {
        context.Features.Set(new CallerFeature(Credentials.Subject));
    }

    return next(context);
});
Serve(feature);

var noHandler = NewHost(9003, services => services.AddApiLite(options => options.Auth.Use(Credentials.Pat())));
Serve(noHandler);

var throwing = NewHost(9004, services =>
{
    services.AddAuthentication("throwing").AddScheme<AuthenticationSchemeOptions, ThrowingHandler>("throwing", null);
    services.AddApiLite(options => options.Auth.Use(new AspNetAuthenticationProvider(
        "throwing", new AuthSchemeDescriptor("throwing", OpenApiSecuritySchemeObject.Http("bearer")))));
});
throwing.UseAuthentication();
Serve(throwing);

foreach (var app in new[] { session, feature, noHandler, throwing })
{
    await app.StartAsync();
}

var setupFailed = false;
foreach (var path in new[] { "/ws", "/ws-reauth" })
{
    await SessionCase(path);
    await BearerCase("feature", 9002, path);
    await BearerCase("nohandler", 9003, path);
    await BearerCase("throwing", 9004, path);
}

return setupFailed ? 1 : 0;

async Task SessionCase(string path)
{
    using var handler = new HttpClientHandler { UseCookies = false, UseProxy = false };
    using var http = new HttpClient(handler);
    using var login = await http.GetAsync("http://127.0.0.1:9001/login");
    var cookie = login.Headers.GetValues("Set-Cookie").First().Split(';')[0];
    using var held = await Open(9001, path, "Cookie", cookie);
    var before = await Ask(held, "whoami");
    using (var request = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:9001/logout"))
    {
        request.Headers.Add("Cookie", cookie);
        using var response = await http.SendAsync(request);
        response.EnsureSuccessStatusCode();
    }

    using var fresh = await Open(9001, path, "Cookie", cookie);
    Report("session", path, before, await Ask(fresh, "whoami"), await Ask(held, "whoami"));
}

async Task BearerCase(string name, int port, string path)
{
    var credential = $"probe-{Guid.NewGuid():N}";
    using var held = await Open(port, path, "Authorization", "Bearer " + credential);
    var before = await Ask(held, "whoami");
    using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
    using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/revoke");
    request.Headers.Add("x-revoke", credential);
    using var response = await http.SendAsync(request);
    response.EnsureSuccessStatusCode();
    var after = await Ask(held, "whoami");
    string freshAnswer;
    try
    {
        using var fresh = await Open(port, path, "Authorization", "Bearer " + credential);
        freshAnswer = await Ask(fresh, "whoami");
    }
    catch (Exception error)
    {
        freshAnswer = $"handshake failed: {error.GetType().Name}";
    }

    Report(name, path, before, freshAnswer, after);
}

void Report(string name, string path, string before, string fresh, string held)
{
    // The control of every case: the credential worked first. "nohandler /ws-reauth" is predicted not to.
    if (!before.StartsWith("user ", StringComparison.Ordinal) && !(name == "nohandler" && path == "/ws-reauth"))
    {
        setupFailed = true;
    }

    Console.WriteLine($"QA {name} {path}: before='{before}' new-connection-after='{fresh}' held-connection-after='{held}'");
}

static async Task<ClientWebSocket> Open(int port, string path, string header, string value)
{
    var socket = new ClientWebSocket();
    socket.Options.AddSubProtocol("apilite.jsonrpc.v1");
    socket.Options.SetRequestHeader(header, value);
    socket.Options.Proxy = null;
    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{port}{path}"), limit.Token);
    return socket;
}

static async Task<string> Ask(ClientWebSocket socket, string message)
{
    using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    try
    {
        await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, limit.Token);
        var buffer = new byte[4096];
        var result = await socket.ReceiveAsync(buffer.AsMemory(), limit.Token);
        return result.MessageType == WebSocketMessageType.Text
            ? Encoding.UTF8.GetString(buffer, 0, result.Count)
            : $"frame {result.MessageType}";
    }
    catch (Exception error)
    {
        return $"NO ANSWER ({error.GetType().Name})";
    }
}

static WebApplication NewHost(int port, Action<IServiceCollection> services)
{
    var builder = WebApplication.CreateSlimBuilder();
    builder.Logging.ClearProviders();
    builder.Services.AddScoped<ScopedProbe>();
    services(builder.Services);
    builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port));
    return builder.Build();
}

static void Serve(WebApplication app)
{
    app.MapApiLite();
    app.Map("/revoke", (RequestDelegate)Credentials.RevokeAsync);
    Transport.Map(app, "/ws", Calls.Own);
    Transport.Map(app, "/ws-reauth", Calls.Reauthenticated);
}

sealed record CallerFeature(string User);

sealed class SessionAuthenticator : IAuthenticator
{
    public string? Authenticate(HttpContext ctx) => ctx.Session.GetString("user");
}

sealed class FeatureAuthenticator : IAuthenticator
{
    public string? Authenticate(HttpContext ctx) => ctx.Features.Get<CallerFeature>()?.User;
}

sealed class ThrowingHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.Ordinal))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!Credentials.Valid(header["Bearer ".Length..]))
        {
            throw new InvalidOperationException("the introspection endpoint is down");
        }

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Credentials.Subject)], Scheme.Name);
        return Task.FromResult(
            AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }
}
