using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RegistrationDeclarationTests
{
    private static (string Endpoints, string Registration) Generated(
        string token, string declarations, BuildProperties properties)
    {
        var compilation = GateHost.Compile(
            "[Authorize] [Get(\"x/{" + token + "}\")] public Task<IResult> A(Guid " + token + ") => null!;", "",
            declarations);
        return (
            GeneratorCompileHarness.Run(compilation, properties, new ApiGenerator())
                .Text("ApiLite.Endpoints.g.cs"),
            GeneratorCompileHarness.Run(compilation, properties, new RegistrationGenerator())
                .Text("ApiLite.Registration.g.cs"));
    }

    private static BuildProperties Property(string name, string value) =>
        new(new Dictionary<string, string>(StringComparer.Ordinal) { ["build_property." + name] = value });

    [Theory(DisplayName = "registration requires the access service for a configured route token the endpoints ask "
                          + "about")]
    [InlineData("ApiLiteTenantRouteToken", "workspaceId", "CanAccessTenant")]
    [InlineData("ApiLiteTenantRouteToken", "orgId", "CanAccessTenant")]
    [InlineData("ApiLiteScopeRouteToken", "projectId", "CanAccessScope")]
    public void A_configured_token_requires_the_access_service(string property, string token, string question)
    {
        var (endpoints, registration) = Generated(token, "", Property(property, token));

        Assert.Contains(question, endpoints);
        Assert.Contains("ITenantAccess", registration);
    }

    [Theory(DisplayName = "on a declaring host registration requires the access service exactly when the endpoints "
                          + "ask it")]
    [InlineData("tenantId", "tenantId", "", true)]
    [InlineData("scopeId", "scopeId", "", true)]
    [InlineData("workspaceId", "workspaceId", "workspaceId", true)]
    [InlineData("orgId", "tenantId", "", false)]
    [InlineData("orgId", "scopeId", "", false)]
    [InlineData("orgId", "orgId", "", false)]
    public void A_declaring_host_requires_what_its_endpoints_ask(
        string declared, string routed, string configured, bool asks)
    {
        var properties = configured.Length == 0
            ? BuildProperties.None
            : Property("ApiLiteTenantRouteToken", configured);

        var (endpoints, registration) = Generated(
            routed, "[assembly: ApiLiteModel(\"" + declared + "\", typeof(Guid), typeof(GateAccess))]\n", properties);

        Assert.Equal(asks, endpoints.Contains("CanAccess", StringComparison.Ordinal));
        Assert.Equal(asks, registration.Contains("ITenantAccess", StringComparison.Ordinal));
    }
}
