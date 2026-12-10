using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

// APIL-146 on a Roslyn-compiled generated module (the pattern of ProviderStartupGeneratedTests): the REST half of F1
// (a provider authenticates before the content-type check), the enumeration of every generated endpoint (AC2), and the
// defensive branches of the chain (CC1) through the generated authentication code, the real MapApiLite and a
// ManualTimeProvider.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class GeneratedChainTests
{
    private const string Add = "/api/v1/things/add";
    private const string One = "/api/v1/things/one";
    private const string Open = "/api/v1/things/open";
    private static readonly TimeSpan Bound = TimeSpan.FromHours(1);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace ChainGen;

        public static class Marker
        {
            public static int Calls;
        }

        public sealed class Payload
        {
            [Required] public string? Name { get; set; }
        }

        [ApiController("things")]
        public sealed class ThingsController
        {
            [Authorize] [Post("add")]
            public Task<IResult> Add(Payload body)
            {
                Marker.Calls++;
                return Task.FromResult(Results.Text("ran:add:" + body.Name, "text/plain"));
            }

            [Authorize] [Get("one")]
            public Task<IResult> One()
            {
                Marker.Calls++;
                return Task.FromResult(Results.Text("ran:one", "text/plain"));
            }

            [Authorize] [Delete("gone")]
            public Task<IResult> Gone()
            {
                Marker.Calls++;
                return Task.FromResult(Results.Text("ran:gone", "text/plain"));
            }

            [Get("open")]
            public Task<IResult> Open() => Task.FromResult(Results.Text("ran:open", "text/plain"));
        }
        """;

    private static readonly Lazy<(ApiLiteModule Module, Assembly Assembly)> Built = new(() =>
    {
        var name = "ChainGen" + Guid.NewGuid().ToString("N");
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, Source, references, uniqueName: false),
            new ApiGenerator(), new ValidationGenerator(), new JsonCodecGenerator(), new OpenApiGenerator(), new RegistrationGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return (ApiLiteRegistry.Modules.Single(m => m.Assembly == name), assembly);
    });

    private static int Ran() => (int)Built.Value.Assembly.GetType("ChainGen.Marker")!.GetField("Calls")!.GetValue(null)!;

    private static void Reset() => Built.Value.Assembly.GetType("ChainGen.Marker")!.GetField("Calls")!.SetValue(null, 0);

    private sealed class Builder(IServiceProvider services) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();

        public IServiceProvider ServiceProvider { get; } = services;

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);

        internal RouteEndpoint[] Endpoints() =>
            [.. DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>()];
    }

    private sealed class Own(string? user) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => user;
    }

    private static Builder Host(Action<ApiLiteOptions> options, TimeProvider? time = null, IAuthenticator? own = null)
    {
        var module = Built.Value.Module;
        Builder? builder = null;
        Isolated(module, () =>
        {
            var services = new ServiceCollection().AddLogging().AddRouting();
            if (time is not null) services.AddSingleton(time);
            services.AddApiLite(options);
            if (own is not null) services.AddSingleton(own);
            builder = new Builder(services.BuildServiceProvider());
            builder.MapApiLite();
        });
        return builder!;
    }

    private static void Isolated(ApiLiteModule module, Action action)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var registry = typeof(ApiLiteRegistry);
        var gate = (System.Threading.Lock)registry.GetField("Gate", flags)!.GetValue(null)!;
        var modules = (List<ApiLiteModule>)registry.GetField("modules", flags)!.GetValue(null)!;
        var hosts = (List<ApiLiteMcpHostRegistration>)registry.GetField("mcpHosts", flags)!.GetValue(null)!;
        lock (gate)
        {
            var savedModules = modules.ToArray();
            var savedHosts = hosts.ToArray();
            modules.Clear();
            hosts.Clear();
            modules.Add(module);
            try { action(); }
            finally
            {
                modules.Clear();
                modules.AddRange(savedModules);
                hosts.Clear();
                hosts.AddRange(savedHosts);
            }
        }
    }

    // On a pool thread, and handed back as the task the request left in flight: a step that blocked on its provider would
    // never hand it back, and the test awaiting it would hang under its per-test timeout.
    private static async Task<(Task Request, HttpContext Context)> Begin(
        Builder builder, string route, string method = "GET", string? contentType = null, string body = "")
    {
        Reset();
        var endpoint = builder.Endpoints().Single(e => e.RoutePattern.RawText == route);
        var context = new DefaultHttpContext { RequestServices = builder.ServiceProvider };
        context.Request.Method = method;
        context.Request.ContentType = contentType;
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        context.Response.Body = new MemoryStream();
        var handed = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(() =>
        {
            try { handed.SetResult(endpoint.RequestDelegate!(context)); }
            catch (Exception e) { handed.SetException(e); }
        });
        return (await handed.Task, context);
    }

    private static async Task<(int Status, string Body, string? Challenge)> Send(
        Builder builder, string route, string method = "GET", string? contentType = null, string body = "")
    {
        var (request, context) = await Begin(builder, route, method, contentType, body);
        await request;
        return Read(context);
    }

    private static (int Status, string Body, string? Challenge) Read(HttpContext context) =>
        (context.Response.StatusCode, Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()),
            context.Response.Headers.WWWAuthenticate.Count == 0 ? null : context.Response.Headers.WWWAuthenticate.ToString());

    private static FakeAuthenticationProvider Fake(string name, params FakeAuthStep[] steps) => new(name, steps);

    private static AuthPrincipal User(string subject = "11111111-1111-1111-1111-111111111111") => new(subject, "fake", CredentialKind.Bearer);

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 F1] a generated protected REST action with a body, a provider and no IAuthenticator of its own answers 401 for a missing or a rejected credential before the content-type check, calls the provider and never runs")]
    [InlineData("missing", null)]
    [InlineData("rejected", null)]
    [InlineData("challenge", "Bearer realm=\"chain\", error=\"invalid_token\"")]
    public async Task A_rest_provider_authenticates_before_the_content_type_check(string credential, string? challenge)
    {
        var provider = Fake("a", credential switch
        {
            "missing" => FakeAuthStep.Anonymous(),
            "rejected" => FakeAuthStep.Failed(),
            _ => FakeAuthStep.Challenge(new AuthChallenge("Bearer") { Realm = "chain", Error = "invalid_token" }),
        });
        var host = Host(o => o.Auth.Rest.Use(provider));

        var (status, body, header) = await Send(host, Add, "POST", "text/plain", "not json");

        Assert.Equal(401, status);
        Assert.Equal("{\"error\":\"Unauthorized\"}", body);
        Assert.Equal(challenge, header);
        Assert.Equal(1, provider.Calls);
        Assert.Equal(0, Ran());
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 F1] an accepted credential reaches the generated content-type check (400, the generated binder's refusal) and then the action (200)")]
    public async Task An_accepted_credential_reaches_the_content_type_check_and_the_action()
    {
        var host = Host(o => o.Auth.Rest.Use(Fake("a", FakeAuthStep.Authenticated(User()))));

        var wrong = await Send(host, Add, "POST", "text/plain", "not json");
        var right = await Send(host, Add, "POST", "application/json", "{\"name\":\"x\"}");

        Assert.Equal(400, wrong.Status);
        Assert.Equal("{\"error\":\"request body must be JSON\"}", wrong.Body);
        Assert.Equal(200, right.Status);
        Assert.Equal("ran:add:x", right.Body);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC2] every endpoint the generated module maps carries the awaited-step marker, and an endpoint registered outside the convention fails the enumeration")]
    public void Every_generated_endpoint_is_marked()
    {
        var host = Host(o => o.Auth.Rest.Use(Fake("a")));
        host.MapGet("/api/v1/stray", (HttpContext c) => Task.CompletedTask);

        var all = host.Endpoints();
        var generated = all.Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1/things/", StringComparison.Ordinal)).ToArray();
        var unmarked = all.Where(e => e.Metadata.GetMetadata<AuthChainStep>() is null).Select(e => e.RoutePattern.RawText!).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(4, generated.Length);
        Assert.All(generated, e => Assert.Equal(AuthSurface.Rest, e.Metadata.GetMetadata<AuthChainStep>()!.Surface));
        Assert.Equal(["/api/v1/stray", "/openapi.json"], unmarked);
    }

    public static TheoryData<string> FailClosed => new() { "throws", "faults", "failed", "undefined kind" };

    [Theory(DisplayName = "[SEC][UC-029] [APIL-146 AC5] on a generated action a provider that throws, faults, fails or answers an undefined kind gives 401, does not run the action and is not followed by the next provider")]
    [MemberData(nameof(FailClosed))]
    public async Task A_failing_provider_fails_closed(string how)
    {
        IAuthenticationProvider first = how switch
        {
            "throws" => Fake("a", FakeAuthStep.Throw(new InvalidOperationException("boom"))),
            "faults" => Fake("a", FakeAuthStep.Fault(new InvalidOperationException("boom"))),
            "failed" => Fake("a", FakeAuthStep.Failed()),
            _ => ScriptedProvider.Undefined(),
        };
        var next = Fake("b", FakeAuthStep.Authenticated(User()));
        var host = Host(o => o.Auth.Rest.Use(first).Use(next));

        var (status, body, header) = await Send(host, One);

        Assert.Equal(401, status);
        Assert.Equal("{\"error\":\"Unauthorized\"}", body);
        Assert.Null(header);
        Assert.Equal(0, next.Calls);
        Assert.Equal(0, Ran());
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC6] on a generated action Anonymous from a passes to b, and the list order decides between two credentials")]
    public async Task The_chain_walks_in_list_order()
    {
        var a = Fake("a");
        var b = Fake("b", FakeAuthStep.Authenticated(User()));
        var c = Fake("c", FakeAuthStep.Authenticated(User("22222222-2222-2222-2222-222222222222")));
        var host = Host(o => o.Auth.Rest.Use(a).Use(b).Use(c));

        var (status, body, _) = await Send(host, One);

        Assert.Equal(200, status);
        Assert.Equal("ran:one", body);
        Assert.Equal((1, 1, 0), (a.Calls, b.Calls, c.Calls));
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC9] on a generated action every provider Anonymous leaves no caller: 401, and the unprotected action beside it is served")]
    public async Task All_anonymous_is_a_401_on_a_protected_action()
    {
        var host = Host(o => o.Auth.Rest.Use(Fake("a")));

        var protectedAction = await Send(host, One);
        var open = await Send(host, Open);

        Assert.Equal(401, protectedAction.Status);
        Assert.Equal(200, open.Status);
        Assert.Equal(0, Ran());
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC5] on a generated action the bound is the injected clock: pending one tick before it, 401 at it, and a provider that outlives it changes nothing", Timeout = 20000)]
    public async Task The_time_bound_is_the_injected_clock()
    {
        var time = new ManualTimeProvider();
        var source = new TaskCompletionSource<AuthResult?>();
        var host = Host(o =>
        {
            o.Auth.ProviderTimeout = Bound;
            o.Auth.Rest.Use(ScriptedProvider.Deaf(source));
        }, time);

        var (request, context) = await Begin(host, One);
        time.Advance(Bound - Tick);
        for (var i = 0; i < 1000 && !request.IsCompleted; i++) await Task.Yield();
        Assert.False(request.IsCompleted);
        time.Advance(Tick);
        await request;
        source.SetResult(AuthResult.Authenticated(User()));

        Assert.Equal(401, Read(context).Status);
        Assert.Equal(0, Ran());
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 AC4] on a generated action the request is in flight while a provider is pending, and runs once the provider answers", Timeout = 20000)]
    public async Task The_request_is_in_flight_while_a_provider_is_pending()
    {
        var source = new TaskCompletionSource<AuthResult>();
        var host = Host(o => o.Auth.Rest.Use(Fake("a", FakeAuthStep.Await(source))));

        var (request, context) = await Begin(host, One);

        Assert.False(request.IsCompleted);
        source.SetResult(AuthResult.Authenticated(User()));
        await request;
        Assert.Equal(200, Read(context).Status);
        Assert.Equal(1, Ran());
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146] on a generated action an aborted request is Failed and never anonymous", Timeout = 20000)]
    public async Task An_aborted_request_fails_closed()
    {
        var abort = new CancellationTokenSource();
        var host = Host(o => o.Auth.Rest.Use(ScriptedProvider.Deaf(new TaskCompletionSource<AuthResult?>())));
        Reset();
        var endpoint = host.Endpoints().Single(e => e.RoutePattern.RawText == One);
        var context = new DefaultHttpContext { RequestServices = host.ServiceProvider, RequestAborted = abort.Token };
        context.Response.Body = new MemoryStream();

        var handed = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(() => handed.SetResult(endpoint.RequestDelegate!(context)));
        var request = await handed.Task;
        Assert.False(request.IsCompleted);
        abort.Cancel();
        await request;

        Assert.Equal(401, Read(context).Status);
        Assert.Equal(0, Ran());
    }

    [Fact(DisplayName = "[UC-029] [APIL-146 C4] a host's own IAuthenticator, registered after AddApiLite, answers the generated action as it always did and the step asks no provider")]
    public async Task A_host_authenticator_is_left_alone()
    {
        var host = Host(_ => { }, own: new Own("11111111-1111-1111-1111-111111111111"));

        var (status, body, _) = await Send(host, One);

        Assert.Equal(200, status);
        Assert.Equal("ran:one", body);
    }

    [Fact(DisplayName = "[SEC][UC-029] [APIL-146 C3] with the facade registered a generated host with neither an IAuthenticator nor a provider is refused naming IAuthenticator")]
    public void The_facade_does_not_satisfy_the_requirement()
    {
        var module = Built.Value.Module;
        Isolated(module, () =>
        {
            var builder = new Builder(new ServiceCollection().AddLogging().AddRouting().AddApiLite().BuildServiceProvider());

            var thrown = Assert.Throws<InvalidOperationException>(() => builder.MapApiLite());

            Assert.Contains("Neemle.ApiLite.IAuthenticator, needed by", thrown.Message, StringComparison.Ordinal);
            Assert.Empty(builder.DataSources);
        });
    }
}
