using System.Collections.Immutable;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class GateUseReadTests
{
    private const string Members = """
        [OrgAdmin] public Task Admin() => Task.CompletedTask;
        [ProjectNamed("billing")] [OrgMember] public Task Named() => Task.CompletedTask;
        [ProjectEdit] public Task Edit() => Task.CompletedTask;
        [ProjectNamed(null!)] public Task Blank() => Task.CompletedTask;
        [ProjectEither] public Task Either() => Task.CompletedTask;
        [ProjectEither("x")] public Task EitherNamed() => Task.CompletedTask;
        [Foreign1.OrgAdmin] [Foreign2.ProjectEdit] [Foreign3.ProjectNamed("z")] public Task Foreign() =>
            Task.CompletedTask;
        public Task Plain() => Task.CompletedTask;
        [Authorize] [OrgAdmin] [RequirePermission("p")] [AuditPermissionDenial("e", "a")]
        [Get("x/{orgId}")] [McpTool("t.both")] public Task Both() => Task.CompletedTask;
        """;

    private static readonly CSharpCompilation Host = GateHost.Compile(Members);

    private static readonly ModelDeclarations Declared = ModelDeclarations.Read(Host);

    private static ActionSecurity.Security Of(string method) =>
        ActionSecurity.Of(GateHost.Method(Host, method), Declared);

    [Fact(DisplayName = "the gate uses of an action are the declared gate attributes it carries, with the model, "
                        + "the string argument and whether the model has a parent")]
    public void An_action_reports_the_declared_gates_it_carries()
    {
        Assert.Equal([new GateUse("OrgAdminAttribute", "orgId", null, false)], Of("Admin").Gates);
        Assert.Equal(
            [new GateUse("OrgMemberAttribute", "orgId", null, false),
                new GateUse("ProjectNamedAttribute", "projectId", "billing", true)],
            Of("Named").Gates);
        Assert.Equal([new GateUse("ProjectEditAttribute", "projectId", null, true)], Of("Edit").Gates);
    }

    [Fact(DisplayName = "an argument that is not a string, or none at all, still marks the gate: its argument is "
                        + "empty, so the host method is asked with an empty text")]
    public void A_gate_attribute_without_a_string_argument_is_still_a_gate()
    {
        Assert.Equal([new GateUse("ProjectNamedAttribute", "projectId", "", true)], Of("Blank").Gates);
        Assert.Equal([new GateUse("ProjectEitherAttribute", "projectId", "", true)], Of("Either").Gates);
        Assert.Equal([new GateUse("ProjectEitherAttribute", "projectId", "x", true)], Of("EitherNamed").Gates);
    }

    [Fact(DisplayName = "three attributes that share their simple name with a declared gate but sit in other "
                        + "namespaces are no gate")]
    public void A_foreign_attribute_of_the_same_name_is_not_a_gate()
    {
        Assert.Empty(Of("Foreign").Gates);
        Assert.Empty(Of("Plain").Gates);
    }

    [Fact(DisplayName = "a host with no declarations reports no gate and no model token, whatever the action carries")]
    public void A_host_with_no_declarations_reports_none()
    {
        var method = GateHost.Method(Host, "Named");
        var routeTokens = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "orgId", "projectId", "other");

        var security = ActionSecurity.Of(method, ModelDeclarations.Empty, routeTokens);

        Assert.Empty(security.Gates);
        Assert.Empty(security.ModelTokens);
        Assert.Empty(ActionSecurity.TokensOf(ModelDeclarations.Empty, routeTokens));
    }

    [Fact(DisplayName = "the model tokens of an action are the declared tokens its route names, ignoring case, and "
                        + "no token the host did not declare")]
    public void The_route_names_only_declared_tokens()
    {
        Assert.Equal(
            ["orgId", "projectId"],
            ActionSecurity.TokensOf(Declared, ImmutableHashSet.Create(
                StringComparer.OrdinalIgnoreCase, "PROJECTID", "other", "orgid", "tenantId")).ToArray());
        Assert.Equal(
            ["projectId"], ActionSecurity.TokensOf(Declared, ImmutableHashSet.Create("projectId", "Org")).ToArray());
        Assert.Empty(ActionSecurity.TokensOf(Declared, ImmutableHashSet.Create("a", "b", "c")));
    }

    [Fact(DisplayName = "one function reads an action that is both a REST endpoint and an [McpTool]: the same "
                        + "authentication, permission, denial audit and gate uses reach both surfaces")]
    public void One_function_serves_a_rest_endpoint_and_an_mcp_tool()
    {
        var method = GateHost.Method(Host, "Both");
        var rest = ActionSecurity.Of(method, Declared, ImmutableHashSet.Create("orgId"));
        var tool = ActionSecurity.Of(method, Declared);
        var earlier = ActionSecurity.Of(method);

        Assert.True(rest.Authorize);
        Assert.Equal("p", rest.Permission);
        Assert.Single(rest.DenialAudits);
        Assert.Equal([new GateUse("OrgAdminAttribute", "orgId", null, false)], rest.Gates);
        Assert.Equal(["orgId"], rest.ModelTokens);
        Assert.Equal(rest.Gates, tool.Gates);
        Assert.Empty(tool.ModelTokens);
        Assert.Equal(rest.Authorize, earlier.Authorize);
        Assert.Equal(rest.Permission, earlier.Permission);
        Assert.Equal(rest.DenialAudits.ToArray(), earlier.DenialAudits.ToArray());
        Assert.Empty(earlier.Gates);
    }
}
