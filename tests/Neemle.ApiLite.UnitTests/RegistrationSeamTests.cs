using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class RegistrationSeamTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Seam
        {
            public sealed class Store { }

            public sealed record Thing(Guid Id, string Name);

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Name;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class SeamJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                public static SeamJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => null;

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing> Thing =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing>)System.Text.Json.JsonSerializerOptions.Default.GetTypeInfo(typeof(Thing));
            }

            [ApiController("things")]
            public sealed class ThingsController(
                Store store, System.Collections.Generic.IEnumerable<Store> all,
                Func<System.Threading.CancellationToken, System.Threading.Tasks.ValueTask<(Guid? A, string? B)>> stamp)
            {
                [McpTenancy(McpTenancyClass.TenantFree, Reason = "fixture")]
                [McpTool("things.get", Description = "read one thing", Mask = "Thing not found",
                    View = typeof(ThingView), Serialized = typeof(SeamJson))]
                [Get("{id}")]
                public Task<Outcome<Thing>> Get(Guid id) => Task.FromResult(Outcome<Thing>.Ok(new Thing(id, "seen " + id)));

                [Authorize]
                [Delete("{id}")]
                public Task<Outcome<Thing>> Remove(Guid id) => Task.FromResult(Outcome<Thing>.NotFound("gone"));

                [RequirePermission("things.audit")]
                [Get("w/{tenantId}")]
                public Task<Outcome<Thing>> Audit(Guid tenantId) => Task.FromResult(Outcome<Thing>.NotFound("none"));
            }

            [McpToolHost]
            public partial class SeamMcp : McpHost;
        }
        """;

    private static readonly Lazy<(Assembly Assembly, string Registration, string McpRegistration)> Built = new(Build);

    private static (Assembly, string, string) Build()
    {
        var name = "Seam" + Guid.NewGuid().ToString("N");
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }.Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, Source, references, uniqueName: false),
            new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new RegistrationGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return (GeneratorCompileHarness.EmitAndLoad(run), run.Text(RegistrationGenerator.Hint), run.Text(RegistrationGenerator.McpHint));
    }

    private static ApiLiteModule Module()
    {
        var (assembly, _, _) = Built.Value;
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return Assert.Single(ApiLiteRegistry.Modules, m => m.Assembly == assembly.GetName().Name);
    }

    [Fact(DisplayName = "the generated module initializer registers the assembly with every service its actions resolve")]
    public void The_module_initializer_registers_every_needed_service()
    {
        Assert.Contains("[global::System.Runtime.CompilerServices.ModuleInitializer]", Built.Value.Registration, StringComparison.Ordinal);
        Assert.Contains(Module().Requires, r => r.Service.IsGenericType && r.Service.GetGenericTypeDefinition() == typeof(IEnumerable<>));
        var needs = Module().Requires.Where(r => !r.Service.IsGenericType).ToDictionary(r => r.Service.FullName!, r => r.NeededBy, StringComparer.Ordinal);

        Assert.Equal(
            new[] { "Neemle.ApiLite.IAdmissionStage", "Neemle.ApiLite.IAuthenticator", "Neemle.ApiLite.IAuthorizer", "Neemle.ApiLite.ITenantAccess", "Seam.Store" },
            needs.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("ThingsController.Remove", needs["Neemle.ApiLite.IAuthenticator"], StringComparison.Ordinal);
        Assert.Contains("ThingsController.Audit", needs["Neemle.ApiLite.IAuthenticator"], StringComparison.Ordinal);
        Assert.DoesNotContain("ThingsController.Get", needs["Neemle.ApiLite.IAuthenticator"], StringComparison.Ordinal);
        Assert.Contains("ThingsController.Audit", needs["Neemle.ApiLite.IAuthorizer"], StringComparison.Ordinal);
        Assert.Contains("ThingsController.Audit", needs["Neemle.ApiLite.ITenantAccess"], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the start-up check names each missing service once, with the actions that need it, and passes what is registered")]
    public void The_startup_check_names_what_is_missing()
    {
        var provider = new ServiceCollection().AddApiLite().AddSingleton<Seam>().BuildServiceProvider();
        var registered = new FacadeAwareServiceCheck(
            provider.GetRequiredService<IServiceProviderIsService>(), provider.GetRequiredService<FacadeRegistration>());
        var all = Module();
        var module = new ApiLiteModule(all.Assembly, all.MapEndpoints, all.OpenApiPaths, all.OpenApiSchemas,
            [.. all.Requires.Where(r => !r.NeededBy.Contains("(constructor)", StringComparison.Ordinal))]);

        var missing = ApiLiteExtensions.Missing(registered, [module]);

        Assert.Equal(3, missing.Count);
        Assert.StartsWith("- Neemle.ApiLite.IAuthenticator, needed by ", missing[0], StringComparison.Ordinal);
        Assert.Contains("ThingsController.Remove", missing[0], StringComparison.Ordinal);
        Assert.DoesNotContain(missing, m => m.Contains("IAdmissionStage", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "an MCP host deriving from McpHost is registered and answers tools/list and tools/call through the generated dispatcher")]
    public async Task The_mcp_host_is_registered_and_dispatches()
    {
        var (assembly, _, mcp) = Built.Value;
        Assert.Contains("protected override", mcp, StringComparison.Ordinal);
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var registration = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);

        var services = new ServiceCollection().AddSingleton(assembly.GetType("Seam.Store")!)
            .AddSingleton<Func<CancellationToken, ValueTask<(Guid? A, string? B)>>>(_ => ValueTask.FromResult<(Guid?, string?)>((null, null)))
            .BuildServiceProvider();
        var host = registration.Create(services);
        var options = new ApiLiteOptions();
        using var list = JsonDocument.Parse("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        using var call = JsonDocument.Parse("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"things.get","arguments":{"id":"00000000-0000-0000-0000-000000000000"}}}""");

        Assert.Contains("\"things.get\"", await host.AnswerAsync("tools/list", list.RootElement, "1", new McpCaller(null), services, options), StringComparison.Ordinal);
        Assert.Contains("seen " + Guid.Empty, await host.AnswerAsync("tools/call", call.RootElement, "2", new McpCaller(null), services, options), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Bound or Resolved tool is refused by the default McpHost until the host admits tenants")]
    public async Task The_default_host_refuses_tenant_free_tools()
    {
        var refusal = await new Refusing().Admit(McpTenancyClass.Bound);
        Assert.NotNull(refusal);
        Assert.Contains("AdmitTenancy", refusal, StringComparison.Ordinal);
        Assert.Null(await new Refusing().Admit(McpTenancyClass.TenantFree));
    }

    private sealed class Seam;

    private sealed class Refusing : McpHost
    {
        public Task<string?> Admit(McpTenancyClass scope) =>
            AdmitTenancy(new ServiceCollection().BuildServiceProvider(), "1", Guid.Empty, scope, null, null, null, null);
    }
}
