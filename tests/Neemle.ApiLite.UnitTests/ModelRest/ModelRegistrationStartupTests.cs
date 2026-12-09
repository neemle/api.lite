using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelRegistrationStartupTests
{
    private const string Controller = """
        [ApiController("things")]
        public sealed class ThingsController
        {
            [Authorize] [Get("{tenantId}")] public Task<IResult> Read(Guid tenantId) => null!;
            [Get("open")] public Task<IResult> Open() => null!;
        }
        """;

    private static Assembly Build(string declarations)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }.Select(f => Path.Combine(AppContext.BaseDirectory, f)));
        var trees = new[]
        {
            GeneratorCompileHarness.Parse(ModelRestHosts.Usings + declarations, null, "Declarations.cs"),
            GeneratorCompileHarness.Parse(ModelRestHosts.Usings + ModelRestHosts.LeaseVibeTypes + Controller, null, "Types.cs"),
        };
        var compilation = GeneratorCompileHarness.Compile("Startup" + Guid.NewGuid().ToString("N"), trees, references);
        var run = GeneratorCompileHarness.Run(
            compilation, new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new RegistrationGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return GeneratorCompileHarness.EmitAndLoad(run);
    }

    private static List<string> Missing(Assembly assembly, Action<IServiceCollection>? register = null)
    {
        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        var module = Assert.Single(ApiLiteRegistry.Modules, m => m.Assembly == assembly.GetName().Name);
        var services = new ServiceCollection().AddApiLite();
        register?.Invoke(services);
        return ApiLiteExtensions.Missing(
            services.BuildServiceProvider().GetRequiredService<IServiceProviderIsService>(), [module]).ToList();
    }

    [Fact(DisplayName = "start-up names the declared service a route's model needs when it is not registered, and "
                        + "asks the earlier access service of no declaring host")]
    public void A_missing_declared_service_is_named()
    {
        var assembly = Build(ModelRestHosts.LeaseVibe);

        var missing = Missing(assembly);

        Assert.Contains(missing, m => m.StartsWith("- LvAccess, needed by ", StringComparison.Ordinal)
            && m.Contains("ThingsController.Read", StringComparison.Ordinal));
        Assert.DoesNotContain(missing, m => m.Contains("ITenantAccess", StringComparison.Ordinal));
        Assert.DoesNotContain(missing, m => m.StartsWith("- LvAccess", StringComparison.Ordinal)
            && m.Contains("ThingsController.Open", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "start-up passes once the declared service is registered")]
    public void A_registered_declared_service_is_not_missing()
    {
        var assembly = Build(ModelRestHosts.LeaseVibe);

        var missing = Missing(assembly, services => services.AddSingleton(assembly.GetType("LvAccess")!));

        Assert.DoesNotContain(missing, m => m.Contains("LvAccess", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a host with no model requires no access service at start-up")]
    public void A_host_without_models_requires_none()
    {
        var assembly = Build("");

        var missing = Missing(assembly);

        Assert.DoesNotContain(missing, m => m.Contains("LvAccess", StringComparison.Ordinal));
    }
}
