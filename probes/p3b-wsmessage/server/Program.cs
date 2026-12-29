// APIL-228 (probe, never merge): the per-message context of D6, under four hosts in one process.
//   8080 / 8081  "lib":    a provider of the library, PatAuthenticationProvider
//   8082 / 8083  "scheme": an ASP.NET authentication handler, asked by the library's AspNetAuthenticationProvider
//   8084 / 8085  "user":   an ASP.NET authentication handler run by the authentication middleware, and the host's own
//                          IAuthenticator, which reads HttpContext.User
//   8086 / 8087  "static": MUTANT, "lib" with an IHttpContextAccessor that is one static field
// The first port of a pair speaks HTTP/1.1, the second HTTP/2 without TLS. "/ws" is D6 as written on every host; the
// other paths are planted mutants of it, or candidate changes that are only observed.
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Neemle.ApiLite;

ApiLiteRegistry.Register(new ApiLiteModule(
    "probe", Operation.Map, "", "", new ApiLiteRequirement(typeof(IAuthenticator), "the operation of the probe")));

var lib = NewHost(8080, services => services.AddApiLite(options => options.Auth.Use(Credentials.Pat())));
Serve(lib, ("/ws", Calls.Own), ("/ws-shared", Calls.Shared), ("/ws-restore", Calls.Restore),
    ("/ws-unlinked", Calls.Unlinked), ("/ws-shared-response", Calls.SharedResponse), ("/ws-uncleared", Calls.Uncleared));

var scheme = NewHost(8082, services =>
{
    AddHandler(services);
    services.AddApiLite(options => options.Auth.Use(Credentials.Delegated()));
});
scheme.UseAuthentication();
Serve(scheme, ("/ws", Calls.Own), ("/ws-shared", Calls.Shared));

var user = NewHost(8084, services =>
{
    AddHandler(services);
    services.AddApiLite();
    services.AddSingleton<IAuthenticator, UserClaimAuthenticator>();
});
user.UseAuthentication();
Serve(user, ("/ws", Calls.Own), ("/ws-own-user", Calls.OwnUser), ("/ws-reauth", Calls.Reauthenticated));

var statics = NewHost(8086, services =>
{
    services.AddSingleton<IHttpContextAccessor, StaticAccessor>();
    services.AddApiLite(options => options.Auth.Use(Credentials.Pat()));
});
Serve(statics, ("/ws", Calls.Own));

await scheme.StartAsync();
await user.StartAsync();
await statics.StartAsync();
await lib.RunAsync();

static WebApplication NewHost(int port, Action<IServiceCollection> services)
{
    var builder = WebApplication.CreateSlimBuilder();
    builder.Services.AddScoped<ScopedProbe>();
    services(builder.Services);
    builder.WebHost.ConfigureKestrel(kestrel =>
    {
        kestrel.ListenAnyIP(port, listen => listen.Protocols = HttpProtocols.Http1);
        kestrel.ListenAnyIP(port + 1, listen => listen.Protocols = HttpProtocols.Http2);
    });
    return builder.Build();
}

static void AddHandler(IServiceCollection services) =>
    services.AddAuthentication(Credentials.Scheme)
        .AddScheme<AuthenticationSchemeOptions, ProbeHandler>(Credentials.Scheme, null);

static void Serve(WebApplication app, params (string Path, Calls Calls)[] sockets)
{
    app.MapApiLite();
    app.Map("/revoke", (RequestDelegate)Credentials.RevokeAsync);
    foreach (var (path, calls) in sockets)
    {
        Transport.Map(app, path, calls);
    }
}
