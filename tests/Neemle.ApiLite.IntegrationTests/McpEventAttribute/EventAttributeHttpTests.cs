using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class EventAttributeHttpTests : IAsyncLifetime
{
    private const string Holder = EventsHttpRig.Granted;

    private const string Other = EventsHttpRig.Plain;

    private const string Declarations = """
        using Neemle.ApiLite;

        namespace EvHttp;

        [McpToolHost]
        public partial class Host : McpHost;

        [McpEvent("alert.raised")]
        [RequirePermission("alerts.read")]
        public sealed record AlertRaised(string Text);
        """;

    private const string Named = "{\"name\":\"alert.raised\",\"cursor\":null}";

    private LoopbackMcpHost host = null!;

    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        var registration = Load();
        host = await LoopbackMcpHost.StartAsync(
            services =>
            {
                services.AddApiLite(options =>
                {
                    options.Mcp.Events = true;
                    options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Push;
                });
                services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
                services.AddSingleton<IAuthorizer, GrantsHolder>();
            },
            app => McpEndpoint.Map(app, registration, app.Services.GetRequiredService<ApiLiteOptions>()));
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-114 AC1] over HTTP a declared permission type is listed to its holder "
                          + "and to no other caller, signed in or not")]
    [InlineData(Holder, true)]
    [InlineData(Other, false)]
    [InlineData(null, false)]
    public async Task Listed(string? user, bool listed)
    {
        using var response = await SendAsync("events/list", null, user, null);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(200, (int)response.StatusCode);
        Assert.Equal(listed, body.Contains("\"name\":\"alert.raised\"", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-114 AC3] over HTTP events/poll and the opening of events/stream answer "
                          + "-32024 to a caller without the permission")]
    [InlineData("events/poll", Other)]
    [InlineData("events/poll", null)]
    [InlineData("events/stream", Other)]
    [InlineData("events/stream", null)]
    public async Task Refused(string method, string? user)
    {
        using var response = await SendAsync(method, Named, user, "alert.raised");

        Assert.Contains("\"code\":-32024", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-045] [APIL-114 AC3] over HTTP the holder polls the type and opens its stream")]
    public async Task Admitted()
    {
        using var polled = await SendAsync("events/poll", Named, Holder, "alert.raised");
        using var opened = await SendAsync("events/stream", Named, Holder, "alert.raised");

        Assert.Contains("\"cursor\":", await polled.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal("text/event-stream", opened.Content.Headers.ContentType!.MediaType);
    }

    private async Task<HttpResponseMessage> SendAsync(string method, string? parameters, string? user, string? name)
    {
        using var request = EventsHttpRig.Request(method, parameters, EventsHttpRig.Version, name);
        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        if (method == "events/stream") request.Headers.Add("Accept", "text/event-stream");
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
    }

    private static ApiLiteMcpHostRegistration Load()
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("EventHttp", Declarations, references), new RegistrationGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        return RegistryAlone.Run((_, hosts) =>
        {
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            return Assert.Single(hosts, h => h.Assembly == assembly.GetName().Name);
        });
    }

    private sealed class GrantsHolder : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission) =>
            Task.FromResult(userId == Holder && permission == "alerts.read");
    }
}
