using System.Reflection;
using Neemle.ApiLite.Generator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class EndpointRuntimeHarness
{
    internal const string EndpointsFile = "ApiLite.Endpoints.g.cs";

    private static readonly Type[] ReferenceAnchors =
    [
        typeof(object),
        typeof(IAuthenticator),
        typeof(ApiControllerAttribute),
        typeof(ITenantAccess),
        typeof(ApiHelpers),
        typeof(RequestFacts),
        typeof(IResult),
        typeof(Results),
        typeof(EndpointRouteBuilderExtensions),
        typeof(RouteEndpoint),
        typeof(RouteData),
        typeof(ServiceCollection),
        typeof(ServiceProviderServiceExtensions),
    ];

    internal sealed record Built(byte[]? Bytes, string Source, Diagnostic[] GeneratorDiagnostics, Diagnostic[] EmitDiagnostics)
    {
        public Assembly Load()
        {
            AssertNoErrors("generator", GeneratorDiagnostics);
            AssertNoErrors("emit", EmitDiagnostics);
            return Assembly.Load(Bytes!);
        }
    }

    internal sealed record Captured(int StatusCode, byte[] Body, string? ContentType)
    {
        public string Text => System.Text.Encoding.UTF8.GetString(Body);
    }

    internal static MetadataReference[] References()
    {
        Assert.NotEmpty(ReferenceAnchors);
        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location))
            .Select(a => (MetadataReference)TestMetadataCache.FromFile(a.Location))
            .ToArray();
    }

    internal static Built Build(string assemblyName, string source, BuildProperties? properties = null)
    {
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            assemblyName + "_" + Guid.NewGuid().ToString("N"), [tree], References(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var driver = GeneratorCompileHarness.NewDriver(properties ?? BuildProperties.None, new ApiGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics);

        var generated = string.Concat(output.SyntaxTrees
            .Where(t => t.FilePath.EndsWith(EndpointsFile, StringComparison.Ordinal))
            .Select(t => t.ToString()));

        using var ms = new MemoryStream();
        var emit = output.Emit(ms);
        return new Built(emit.Success ? ms.ToArray() : null, generated, [.. generatorDiagnostics], [.. emit.Diagnostics]);
    }

    internal static void AssertNoErrors(string stage, IEnumerable<Diagnostic> diagnostics)
    {
        var errors = diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => $"{d.Id}: {d.GetMessage()}")
            .ToArray();

        Assert.Equal([], errors);
        Assert.True(errors.Length == 0, stage);
    }

    internal static List<RouteEndpoint> Endpoints(Assembly generated, IServiceProvider sp)
    {
        var builder = new CollectingEndpointRouteBuilder(sp);
        var endpointsType = generated.GetTypes()
            .Single(t => t.Namespace == "Neemle.ApiLite.Generated" && t.Name.EndsWith("Endpoints", StringComparison.Ordinal));
        endpointsType.GetMethod("MapApi", BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [builder]);
        return builder.DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>().ToList();
    }

    internal static RouteEndpoint EndpointFor(Assembly generated, string route, IServiceProvider sp, int expectedCount)
    {
        var endpoints = Endpoints(generated, sp);
        Assert.Equal(expectedCount, endpoints.Count);
        return endpoints.Single(e => e.RoutePattern.RawText == route);
    }

    internal static IServiceCollection BaseServices(string? userId)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddRouting();
        services.AddSingleton<IAccountStage, OpenAccountStage>();
        services.AddSingleton<IAuthenticator>(new StubAuthenticator(userId));
        return services;
    }

    internal static async Task<Captured> CaptureAsync(IResult result, IServiceProvider sp)
    {
        var ctx = new DefaultHttpContext { RequestServices = sp };
        var body = new MemoryStream();
        ctx.Response.Body = body;
        await result.ExecuteAsync(ctx);
        return new Captured(ctx.Response.StatusCode, body.ToArray(), ctx.Response.ContentType);
    }

    internal static async Task<Captured> InvokeAsync(
        RouteEndpoint endpoint, IServiceProvider sp, IReadOnlyDictionary<string, string> routeValues,
        Action<HttpContext>? prepare = null)
    {
        var ctx = new DefaultHttpContext { RequestServices = sp };
        foreach (var (key, value) in routeValues) ctx.Request.RouteValues[key] = value;
        prepare?.Invoke(ctx);
        var body = new MemoryStream();
        ctx.Response.Body = body;

        await endpoint.RequestDelegate!(ctx);
        return new Captured(ctx.Response.StatusCode, body.ToArray(), ctx.Response.ContentType);
    }

    private sealed class CollectingEndpointRouteBuilder(IServiceProvider sp) : IEndpointRouteBuilder
    {
        public ICollection<EndpointDataSource> DataSources { get; } = new List<EndpointDataSource>();
        public IServiceProvider ServiceProvider { get; } = sp;
        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }

    internal sealed class StubAuthenticator(string? userId) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => userId;
    }

    internal sealed class StubAuthorizer(bool granted) : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? workspaceId) => Task.FromResult(granted);
    }

    internal sealed class RecordingAuthorizer(bool granted) : IAuthorizer
    {
        public List<(string UserId, string Permission, Guid? TenantId)> Calls { get; } = [];

        public Task<bool> HasPermissionAsync(string userId, string permission, Guid? workspaceId)
        {
            Calls.Add((userId, permission, workspaceId));
            return Task.FromResult(granted);
        }
    }
}
