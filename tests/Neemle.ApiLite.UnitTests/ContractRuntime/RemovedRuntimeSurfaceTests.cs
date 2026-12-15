using System.Reflection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RemovedRuntimeSurfaceTests
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
        | BindingFlags.Static | BindingFlags.FlattenHierarchy;

    private static readonly Type[] Runtime = typeof(McpHost).Assembly.GetTypes();

    [Theory(DisplayName = "[APIL-184] the runtime ships no type of the removed names")]
    [InlineData("ITenantAccess")]
    [InlineData("RequireTenantOwnerAttribute")]
    [InlineData("RequireTenantMemberAttribute")]
    [InlineData("RequireTenantOwnerOrPermissionAttribute")]
    [InlineData("RequireScopeMutateAttribute")]
    [InlineData("McpTenancyAttribute")]
    [InlineData("McpTenancyClass")]
    [InlineData("McpPermission")]
    [InlineData("McpPermissionAnswer")]
    [InlineData("RequestFacts")]
    [InlineData("PermissionDenialAudit")]
    [InlineData("IPermissionDenialAudit")]
    public void A_removed_type_is_gone(string name)
    {
        Assert.Contains(typeof(IAuthorizer), Runtime);
        Assert.DoesNotContain(Runtime, t => t.Name == name);
    }

    [Theory(DisplayName = "[APIL-184] no runtime type has a member of a removed name")]
    [InlineData("SkipTenantResolution")]
    [InlineData("AdmitTenancy")]
    [InlineData("DenialTenant")]
    public void A_removed_member_is_gone(string name) =>
        Assert.Empty(Runtime.SelectMany(t => t.GetMember(name, All)));

    [Theory(DisplayName = "[APIL-184] McpHost has no write-audit or stamp member")]
    [InlineData("Audit")]
    [InlineData("Stamp")]
    public void The_host_member_is_gone(string name)
    {
        Assert.NotEmpty(typeof(McpHost).GetMember("RequiresAuthentication", All));
        Assert.Empty(typeof(McpHost).GetMember(name, All));
    }

    [Fact(DisplayName = "[APIL-184] IAuthorizer is one abstract member that takes the caller and the permission")]
    public void The_authorizer_has_one_abstract_two_parameter_member()
    {
        var method = Assert.IsAssignableFrom<MethodInfo>(Assert.Single(typeof(IAuthorizer).GetMembers(All)));

        Assert.Equal("HasPermissionAsync", method.Name);
        Assert.True(method.IsAbstract);
        Assert.Equal([typeof(string), typeof(string)], method.GetParameters().Select(p => p.ParameterType));
    }
}
