using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class FailClosedTests
{
    private static readonly HostShape Second = HostShape.OrgProject;

    public static TheoryData<string, string> Declared() => new()
    {
        { Named("Reach", Second.ReachRoot), "Reach = \"NoSuchReach\"" },
        { Named("ParentOf", Second.ParentOfChild), "ParentOf = \"NoSuchParent\"" },
        { Named("Permission", Second.PermissionRoot), "Permission = \"NoSuchPermission\"" },
        { Named("Method", Second.GateChild), "Method = \"NoSuchGate\"" },
        { Reach("Guid caller, Guid id"), Reach("Guid id") },
        { ParentOf("Guid?"), ParentOf("Guid") },
    };

    private static string Named(string property, string method) => $"{property} = nameof({Second.Access}.{method})";

    private static string Reach(string parameters) => $"public Task<bool> {Second.ReachRoot}({parameters})";

    private static string ParentOf(string result) => $"public Task<{result}> {Second.ParentOfChild}(Guid id)";

    private static IServiceCollection Services(GateBuild build, bool registered)
    {
        var services = new ServiceCollection().AddApiLite();
        services.AddSingleton<IAuthenticator>(new EndpointRuntimeHarness.StubAuthenticator("x"));
        services.AddSingleton<IAuthorizer>(new EndpointRuntimeHarness.StubAuthorizer(true));
        if (!registered) return services;
        services.AddSingleton(build.Type(build.Shape.Access));
        services.AddSingleton(build.Type(build.Shape.Audit));
        return services;
    }

    private static IReadOnlyList<string> Missing(GateBuild build, bool mcp, bool registered)
    {
        var services = Services(build, registered);
        var isService = services.BuildServiceProvider().GetRequiredService<IServiceProviderIsService>();
        return mcp
            ? ApiLiteExtensions.Missing(isService, [], [build.Registration!])
            : ApiLiteExtensions.Missing(isService, [Module(build)]);
    }

    private static ApiLiteModule Module(GateBuild build) =>
        Assert.Single(ApiLiteRegistry.Modules, m => m.Assembly == build.Assembly.GetName().Name);

    private static Diagnostic[] Errors(string source, bool mcp) =>
        [.. GateBuilds.RunAll("Probe" + Guid.NewGuid().ToString("N"), source).Diagnostics
            .Where(d => d.Severity == DiagnosticSeverity.Error)];

    [Theory(DisplayName = "[APIL-185 AC6] a declared model whose host service is not registered refuses start-up, "
        + "naming the service and the route or tool that needs it")]
    [InlineData("lv", false)]
    [InlineData("lv", true)]
    [InlineData("org", false)]
    [InlineData("org", true)]
    public void A_missing_service_refuses_start_up(string host, bool mcp)
    {
        var shape = HostShape.Named(host);
        var build = mcp ? GateBuilds.Mcp(shape) : GateBuilds.Rest(shape);

        var missing = Missing(build, mcp, registered: false);

        var route = mcp ? "MCP tool root" : "RestController.Root";
        Assert.Contains(
            missing, line => line.StartsWith("- " + shape.Access + ", needed by ", StringComparison.Ordinal));
        Assert.Contains(missing, line => line.Contains(route, StringComparison.Ordinal));
        Assert.DoesNotContain(missing, line => line.Contains("IAuthorizer", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "[APIL-185 AC6] with the declared service registered nothing of the host is missing")]
    [InlineData("lv", false)]
    [InlineData("lv", true)]
    [InlineData("org", false)]
    [InlineData("org", true)]
    public void A_registered_service_passes_start_up(string host, bool mcp)
    {
        var shape = HostShape.Named(host);
        var build = mcp ? GateBuilds.Mcp(shape) : GateBuilds.Rest(shape);

        Assert.Empty(Missing(build, mcp, registered: true));
    }

    [Theory(DisplayName = "[APIL-185 AC6] a declared host method that is missing or has the wrong shape refuses the "
        + "build, on REST and on MCP")]
    [MemberData(nameof(Declared))]
    public void A_missing_method_refuses_the_build(string declared, string broken)
    {
        foreach (var mcp in new[] { false, true })
        {
            var source = mcp ? HostSource.Mcp(Second) : HostSource.Rest(Second);

            var errors = Errors(source.Replace(declared, broken, StringComparison.Ordinal), mcp);

            Assert.Contains(declared, source, StringComparison.Ordinal);
            Assert.Contains(errors, e => e.Id == "APILITE056");
        }
    }

    [Fact(DisplayName = "[APIL-185 AC6] the unbroken host builds clean, so the refusals above are the doing of the "
        + "broken declaration")]
    public void The_unbroken_host_builds_clean()
    {
        Assert.Empty(Errors(HostSource.Rest(Second), false));
        Assert.Empty(Errors(HostSource.Mcp(Second), true));
    }

    [Fact(DisplayName = "[APIL-185 AC6] an MCP tool with no access declaration on a host that declares models refuses "
        + "the build (APILITE022)")]
    public void A_tool_without_a_declaration_refuses_the_build()
    {
        var source = HostSource.Mcp(Second);
        var undeclared = source.Replace(
            "[McpAccess(McpAccessClass.Unscoped, Reason = \"names no model\")]\n", "", StringComparison.Ordinal);

        var errors = Errors(undeclared, true);

        Assert.NotEqual(source, undeclared);
        Assert.Contains(errors, e => e.Id == "APILITE022");
    }

    [Fact(DisplayName = "[APIL-185 AC6] a host with no model needs no access declaration on its tools: the same tool "
        + "builds clean")]
    public void A_host_without_models_declares_no_access()
    {
        Assert.Empty(Errors(BareSource.Mcp(Second), true));
        Assert.Empty(Errors(BareSource.Rest(Second), false));
    }
}
