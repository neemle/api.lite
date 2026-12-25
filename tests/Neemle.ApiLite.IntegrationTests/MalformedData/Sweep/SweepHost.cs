using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class SweepHost : IAsyncLifetime
{
    internal const string User = "55555555-5555-5555-5555-555555555555";

    internal const string Id = "11111111-1111-1111-1111-111111111111";

    private readonly Dictionary<string, Task<Site>> sites = [];
    private readonly List<LoopbackMcpHost> hosts = [];

    internal sealed record Answer(int Status, string? ContentType, string Text, bool Ran);

    internal sealed class Site(HttpClient client, Assembly assembly, string ran)
    {
        internal Assembly Assembly => assembly;

        internal IServiceProvider Services { get; init; } = null!;

        private int Times => (int)assembly.GetType(ran)!.GetField("Times")!.GetValue(null)!;

        internal async Task<Answer> Send(HttpRequestMessage request)
        {
            using var _ = request;
            var before = Times;
            using var response = await client.SendAsync(request);
            return new Answer(
                (int)response.StatusCode, response.Content.Headers.ContentType?.ToString(),
                await response.Content.ReadAsStringAsync(), Times != before);
        }

        internal async Task<int> Status(HttpRequestMessage request)
        {
            using var _ = request;
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            return (int)response.StatusCode;
        }

        internal Task<Answer> Get(string path) => Send(new HttpRequestMessage(HttpMethod.Get, path));

        internal Task<Answer> Post(string path, byte[] body, string contentType = "application/json") =>
            Send(Request(HttpMethod.Post, path, body, contentType));
    }

    internal static HttpRequestMessage Request(
        HttpMethod method, string path, byte[] body, string contentType = "application/json")
    {
        var content = new ByteArrayContent(body);
        content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        return new HttpRequestMessage(method, path) { Content = content };
    }

    internal static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    internal static void AssertRefused(Answer answer, string body) =>
        Assert.Equal((400, body, false), (answer.Status, answer.Text, answer.Ran));

    internal Task<Site> Rest(string mode) => Once("rest-" + mode, () => StartRest(mode));

    internal Task<Site> Mcp() => Once("mcp", StartMcp);

    internal Task<Site> Models(string source, string mode = "jsonlite") =>
        Once(mode + source, () => Start(Build("SweepModels", source, mode), "Sweep.Ran"));

    private Task<Site> Once(string key, Func<Task<Site>> start) =>
        sites.TryGetValue(key, out var site) ? site : sites[key] = start();

    private Task<Site> StartRest(string mode) => Start(Build("Sweep", SweepRest.Source, mode), "Sweep.Ran");

    private static Assembly Build(string name, string source, string mode)
    {
        var properties = new BuildProperties(new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["build_property.ApiLiteJson"] = mode,
        });
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, source, GeneratorCompileHarness.PlatformReferences()), properties,
            new ApiGenerator(), new ValidationGenerator(), new McpToolGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors(mode, run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private Task<Site> Start(Assembly assembly, string ran) =>
        Start(assembly, ran, app => EndpointRuntimeHarness.MapApi(assembly, app));

    private Task<Site> StartMcp()
    {
        var assembly = Build("SweepTools", SweepMcp.Source, "jsonlite");
        var host = assembly.GetType("SweepTools.SweepMcpHost")!;
        var registration = new ApiLiteMcpHostRegistration(
            assembly.GetName().Name!, host.Name, _ => (McpHost)Activator.CreateInstance(host)!);
        return Start(assembly, "SweepTools.Ran",
            app => McpEndpoint.Map(app, registration, app.Services.GetRequiredService<ApiLiteOptions>()));
    }

    private async Task<Site> Start(Assembly assembly, string ran, Action<WebApplication> map)
    {
        var host = await LoopbackMcpHost.StartAsync(services => Register(services, assembly), map);
        hosts.Add(host);
        return new Site(host.Client(), assembly, ran) { Services = host.Services };
    }

    private static void Register(IServiceCollection services, Assembly assembly)
    {
        services.AddApiLite(options =>
        {
            options.McpServerName = "sweep";
            options.Version = "1.0.0";
            options.Mcp.Events = true;
            options.Mcp.EventDelivery = McpEventDelivery.Poll | McpEventDelivery.Push;
        });
        services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
        foreach (var type in assembly.GetTypes().Where(t => t is { IsClass: true, IsPublic: true }
                     && (t.Name.EndsWith("Access", StringComparison.Ordinal)
                         || t.Name.EndsWith("Audit", StringComparison.Ordinal))))
            services.AddSingleton(type);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var host in hosts) await host.DisposeAsync();
    }
}
