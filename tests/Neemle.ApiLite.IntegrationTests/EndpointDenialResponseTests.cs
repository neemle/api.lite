using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class EndpointDenialResponseTests
{
    private static readonly Guid Uid = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ScopeId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private const string HarnessSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "fixture.create")]

        namespace DenialHarness;

        [ApiController("scopes/{scopeId}")]
        public class HarnessScopeController
        {
            [Get("things")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid scopeId) =>
                Task.FromResult(Results.Text("handler-ran:" + scopeId, "text/plain"));
        }

        [ApiController("tenants/{tenantId}")]
        public class HarnessTenantController
        {
            [Get("things")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("handler-ran:" + tenantId, "text/plain"));
        }

        [ApiController("permissioned")]
        public class HarnessPermissionController
        {
            [Get("things")]
            [RequirePermission("fixture.create")]
            public Task<IResult> List([CurrentUser] Guid userId) =>
                Task.FromResult(Results.Text("handler-ran", "text/plain"));
        }

        [ApiController("plain")]
        public class HarnessNoTokenController
        {
            [Get("things")]
            public Task<IResult> List([CurrentUser] Guid userId) =>
                Task.FromResult(Results.Text("handler-ran", "text/plain"));
        }
        """;

    private static readonly Lazy<Built> Generated =
        new(() => Build("DenialHarness", HarnessSource, declarations: TenantDeclarations.Access));
    private static readonly Lazy<Assembly> Loaded = new(() => Generated.Value.Load());

    [Theory]
    [InlineData("/api/v1/scopes/{scopeId}/things")]
    [InlineData("/api/v1/tenants/{tenantId}/things")]
    [InlineData("/api/v1/permissioned/things")]
    public async Task Denied_request_gets_exactly_what_ApiHelpers_Forbidden_produces(string route)
    {
        var expected = await CaptureAsync(ApiHelpers.Forbidden(), Services(true, true, true));
        var actual = await InvokeAsync(route, accessGranted: false, permissionGranted: false);

        Assert.Equal(403, actual.StatusCode);
        Assert.Equal(expected.StatusCode, actual.StatusCode);
        Assert.Equal(expected.Body, actual.Body);
        Assert.Equal(expected.ContentType, actual.ContentType);
        Assert.Equal("{\"error\":\"Forbidden\"}", actual.Text);
        Assert.NotEmpty(actual.Body);
    }

    [Theory]
    [InlineData("/api/v1/scopes/{scopeId}/things", "22222222-2222-2222-2222-222222222222")]
    [InlineData("/api/v1/tenants/{tenantId}/things", "33333333-3333-3333-3333-333333333333")]
    public async Task Granted_request_reaches_the_handler_with_the_validated_id(string route, string expectedId)
    {
        var actual = await InvokeAsync(route, accessGranted: true, permissionGranted: true);

        Assert.Equal(200, actual.StatusCode);
        Assert.Equal("handler-ran:" + expectedId, actual.Text);
    }

    [Fact]
    public async Task Granted_permission_reaches_the_handler()
    {
        var actual = await InvokeAsync("/api/v1/permissioned/things", accessGranted: true, permissionGranted: true);

        Assert.Equal(200, actual.StatusCode);
        Assert.Equal("handler-ran", actual.Text);
    }

    [Fact]
    public async Task Route_with_no_token_and_no_permission_reaches_the_handler_even_when_everything_is_denied()
    {
        var actual = await InvokeAsync("/api/v1/plain/things", accessGranted: false, permissionGranted: false);

        Assert.Equal(200, actual.StatusCode);
        Assert.Equal("handler-ran", actual.Text);
    }

    [Fact]
    public async Task Unauthenticated_request_is_401_with_the_unauthorized_body_and_not_the_denial_body()
    {
        var actual = await InvokeAsync("/api/v1/scopes/{scopeId}/things",
            accessGranted: true, permissionGranted: true, authenticated: false);

        Assert.Equal(401, actual.StatusCode);
        Assert.Equal("{\"error\":\"Unauthorized\"}", actual.Text);
    }

    [Fact]
    public void Generator_emits_the_endpoint_assembly_with_no_errors()
    {
        var built = Build("DenialHarness", HarnessSource, declarations: TenantDeclarations.Access);

        AssertNoErrors("generator", built.GeneratorDiagnostics);
        AssertNoErrors("emit", built.EmitDiagnostics);
        Assert.NotNull(built.Bytes);
    }

    [Fact]
    public void Generated_source_denies_through_ApiHelpers_rather_than_a_second_copy_of_the_json()
    {
        var generated = Generated.Value.Source;

        Assert.Contains("global::Neemle.ApiLite.ApiHelpers.Forbidden()", generated);
        Assert.DoesNotContain("Results.StatusCode(403)", generated);
        Assert.DoesNotContain("\\\"error\\\":\\\"Forbidden\\\"", generated);
    }

    private static async Task<Captured> InvokeAsync(
        string route, bool accessGranted, bool permissionGranted, bool authenticated = true)
    {
        var sp = Services(accessGranted, permissionGranted, authenticated);
        var endpoint = EndpointFor(Loaded.Value, route, sp, expectedCount: 4);
        return await EndpointRuntimeHarness.InvokeAsync(endpoint, sp, new Dictionary<string, string>
        {
            ["scopeId"] = ScopeId.ToString(),
            ["tenantId"] = TenantId.ToString(),
        });
    }

    private static IServiceProvider Services(bool accessGranted, bool permissionGranted, bool authenticated)
    {
        var services = BaseServices(authenticated ? Uid.ToString() : null);
        services.AddSingleton<IAuthorizer>(new StubAuthorizer(permissionGranted));
        services.AddSingleton<ITenantAccess>(new StubAccess(accessGranted));
        return services.BuildServiceProvider();
    }

    private sealed class StubAccess(bool granted) : ITenantAccess
    {
        public Task<bool> CanAccessScope(Guid userId, Guid scopeId) => Task.FromResult(granted);
        public Task<bool> CanAccessTenant(Guid userId, Guid tenantId) => Task.FromResult(granted);
        public Task<Guid?> ScopeTenantId(Guid scopeId) => Task.FromResult<Guid?>(TenantId);

        public Task<Guid?> TenantOwner(Guid tenantId) => throw new NotSupportedException(nameof(TenantOwner));
        public Task<bool> IsTenantMember(Guid userId, Guid tenantId) => throw new NotSupportedException(nameof(IsTenantMember));
        public Task<bool> HasPermission(Guid userId, Guid tenantId, string permission) => throw new NotSupportedException(nameof(HasPermission));
        public Task<bool> CanMutateScope(Guid userId, Guid scopeId) => throw new NotSupportedException(nameof(CanMutateScope));
    }
}
