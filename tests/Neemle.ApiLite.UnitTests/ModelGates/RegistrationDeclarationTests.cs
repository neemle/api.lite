using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RegistrationDeclarationTests
{
    private static (string Endpoints, string Registration) Generated(string token, string declarations)
    {
        var compilation = GateHost.Compile(
            "[Authorize] [Get(\"x/{" + token + "}\")] public Task<IResult> A(Guid " + token + ") => null!;", "",
            declarations);
        return (
            GeneratorCompileHarness.Run(compilation, new ApiGenerator()).Text("ApiLite.Endpoints.g.cs"),
            GeneratorCompileHarness.Run(compilation, new RegistrationGenerator()).Text("ApiLite.Registration.g.cs"));
    }

    private const string Workspace =
        "[assembly: ApiLiteModel(\"workspaceId\", typeof(Guid), typeof(GateAccess), "
        + "Reach = nameof(GateAccess.OrgReach))]\n";

    [Theory(DisplayName = "registration requires the declared access service for a declared token the endpoints ask "
                          + "about, and no earlier access service")]
    [InlineData("workspaceId", "OrgReach", true)]
    [InlineData("orgId", "OrgReach", false)]
    [InlineData("projectId", "ProjectReach", false)]
    public void A_declared_token_requires_the_declared_service(string token, string question, bool own)
    {
        var (endpoints, registration) = Generated(token, own ? Workspace : GateHost.Models);

        Assert.Contains("." + question + "(", endpoints);
        Assert.Contains("typeof(global::GateAccess)", registration);
        Assert.DoesNotContain("ITenantAccess", registration);
    }

    [Theory(DisplayName = "on a declaring host registration requires the access service exactly when the endpoints "
                          + "ask it")]
    [InlineData("tenantId", "tenantId", true)]
    [InlineData("scopeId", "scopeId", true)]
    [InlineData("workspaceId", "workspaceId", false)]
    [InlineData("orgId", "tenantId", false)]
    [InlineData("orgId", "scopeId", false)]
    [InlineData("orgId", "orgId", false)]
    public void A_declaring_host_requires_what_its_endpoints_ask(string declared, string routed, bool asks)
    {
        var (endpoints, registration) = Generated(routed, asks
            ? TenantDeclarations.Access
            : "[assembly: ApiLiteModel(\"" + declared + "\", typeof(Guid), typeof(GateAccess))]\n");

        Assert.Equal(asks, endpoints.Contains("CanAccess", StringComparison.Ordinal));
        Assert.Equal(asks, registration.Contains("ITenantAccess", StringComparison.Ordinal));
    }
}
