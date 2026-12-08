using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class McpToolSecurityShapeTests
{
    [Fact(DisplayName = "the public members of McpToolSecurity are exactly Access and Gate: no resource-class member, "
                        + "no resource id, no mask")]
    public void The_descriptor_has_only_the_access_and_the_gate()
    {
        var members = typeof(McpToolSecurity)
            .GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(x => x is not ConstructorInfo and not MethodInfo { IsSpecialName: true })
            .Select(x => x.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(["Access", "Gate"], members);
    }

    [Fact(DisplayName = "the access a runtime tool declares is a kind and, for a permission, its name; the zero value "
                        + "is no access at all")]
    public void The_access_is_public_authenticated_or_a_named_permission()
    {
        Assert.Equal(McpAccessKind.Public, McpToolAccess.Public.Kind);
        Assert.Equal(McpAccessKind.Authenticated, McpToolAccess.Authenticated.Kind);
        var read = McpToolAccess.Permission("reports.read");
        Assert.Equal(new McpToolAccess(McpAccessKind.Permission, "reports.read"), read);
        Assert.Equal(McpAccessKind.Unset, default(McpToolAccess).Kind);
        Assert.Equal(0, (int)McpAccessKind.Unset);
    }

    [Fact(DisplayName = "the descriptor carries the access it was given and the optional host gate, if any")]
    public async Task The_descriptor_carries_what_it_was_given()
    {
        var plain = new McpToolSecurity(McpToolAccess.Authenticated);
        var gated = new McpToolSecurity(McpToolAccess.Permission("p"), _ => Task.FromResult(false));

        Assert.Null(plain.Gate);
        Assert.Equal(McpAccessKind.Authenticated, plain.Access.Kind);
        Assert.Equal("p", gated.Access.PermissionName);
        Assert.False(await gated.Gate!(null!));
    }

    [Fact(DisplayName = "a handler and a gate are given the invocation: tool name, services, caller, request id and "
                        + "arguments")]
    public async Task A_handler_receives_the_invocation()
    {
        using var arguments = System.Text.Json.JsonDocument.Parse("{\"id\":1}");
        var services = new ServiceCollection().BuildServiceProvider();
        var caller = new McpCaller("u1");
        var invocation = new McpToolInvocation("runtime.one", services, caller, "7", arguments.RootElement);
        var tool = new McpRuntimeTool(
            new McpToolSpec("runtime.one", "d", []), null, new McpToolSecurity(McpToolAccess.Public),
            Echo);

        Assert.Equal("runtime.one/u1/7/1", await tool.Handler!(invocation));
        Assert.NotNull(invocation.Services);
    }

    private static Task<string> Echo(McpToolInvocation call) =>
        Task.FromResult($"{call.Name}/{call.Caller.UserId}/{call.RpcId}/{call.Arguments.GetProperty("id")}");
}
