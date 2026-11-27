using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

public class McpAccountStageEmissionTests
{

    private const string AccountFree = "[McpAccountScope(McpAccountScopeClass.AccountFree, Reason = \"user-level tool\")]";

    private const string BoundOnProject =
        "[McpAccountScope(McpAccountScopeClass.Bound, ProjectArg = \"projectId\")]";

    private const string BoundOnWorkspace =
        "[McpAccountScope(McpAccountScopeClass.Bound, TenantArg = \"ws\")]";

    private const string Resolved =
        "[McpAccountScope(McpAccountScopeClass.Resolved, Kind = ProjectOfKinds.WorkItem, IdArg = \"id\")]";

    private static readonly Regex StageLine = new(
        @"if \(await AdmitAccount\((?<args>[^\n]*)\) is \{\s*\} __account\d+\)\s*\{\s*return __account\d+;\s*\}", RegexOptions.CultureInvariant);

    private static string Generated(string scope, string parameters = "Guid id") =>
        McpAccountScopeClassificationTests.Run(McpAccountScopeClassificationTests.Fixture(scope, parameters)).Generated;

    private static string Stage(string generated)
    {
        var lines = StageLine.Matches(generated);
        Assert.True(lines.Count == 1, $"expected exactly one stage line, found {lines.Count} in:\n{generated}");
        return lines[0].Groups["args"].Value;
    }

    private static List<string> Stages(string generated) =>
        [.. StageLine.Matches(generated).Select(x => x.Groups["args"].Value)];

    private static string ConvertOf(string local) =>
        $"global::System.Convert.ToString({local}, global::System.Globalization.CultureInfo.InvariantCulture)";

    private static string LocalOf(string generated, string argument)
    {
        var match = Regex.Match(
            generated,
            $"var (?<read>__[a-z]\\d+) = [^\\n]*\"{argument}\"[^\\n]*\\n(\\s*if \\(!\\(\\k<read> is \\{{\\s*\\}} (?<bound>__[a-z]\\d+)\\)\\))?");
        Assert.True(match.Success, $"no binding for '{argument}' in:\n{generated}");
        return match.Groups["bound"].Success ? match.Groups["bound"].Value : match.Groups["read"].Value;
    }

    [Fact(DisplayName = "a Bound tool's stage line names its class and carries the declared project argument's local, nothing else")]
    public void A_bound_tool_emits_the_stage_call_with_its_declared_project_local()
    {
        var generated = Generated(BoundOnProject, "Guid id, string projectId");

        var local = LocalOf(generated, "projectId");
        Assert.Equal(
            $"__sp, __id, __uid, global::Neemle.ApiLite.McpAccountScopeClass.Bound, null, {ConvertOf(local)}, null, null",
            Stage(generated));
    }

    [Fact(DisplayName = "a Bound tool declaring a renamed workspace argument carries that local as the workspace and nothing as the project")]
    public void A_bound_tool_emits_the_declared_workspace_local()
    {
        var generated = Generated(BoundOnWorkspace, "Guid id, string ws");

        var local = LocalOf(generated, "ws");
        Assert.Equal(
            $"__sp, __id, __uid, global::Neemle.ApiLite.McpAccountScopeClass.Bound, {ConvertOf(local)}, null, null, null",
            Stage(generated));
    }

    [Fact(DisplayName = "a Bound tool whose project argument is a member of a body shape carries that member's local, not the body")]
    public void A_bound_tool_emits_the_nested_member_local()
    {
        var generated = Generated(OptionalProject, "ThingBody body");

        var local = LocalOf(generated, "projectId");
        Assert.Equal(
            $"__sp, __id, __uid, global::Neemle.ApiLite.McpAccountScopeClass.Bound, null, {ConvertOf(local)}, null, null",
            Stage(generated));
        Assert.Contains($"new global::ScopeFixture.ThingBody(", generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Resolved tool's stage line carries its kind literal and its id argument's local")]
    public void A_resolved_tool_emits_the_kind_literal_and_the_id_local()
    {
        var generated = Generated(Resolved, "Guid id");

        var local = LocalOf(generated, "id");
        Assert.Equal(
            $"__sp, __id, __uid, global::Neemle.ApiLite.McpAccountScopeClass.Resolved, null, null, \"work_item\", {ConvertOf(local)}",
            Stage(generated));
    }

    [Fact(DisplayName = "an AccountFree tool's stage line carries the null literal for every id")]
    public void An_account_free_tool_emits_only_null_literals()
    {
        Assert.Equal(
            "__sp, __id, __uid, global::Neemle.ApiLite.McpAccountScopeClass.AccountFree, null, null, null, null",
            Stage(Generated(AccountFree)));
    }

    [Fact(DisplayName = "an AccountFree tool that takes an argument named projectId or workspaceId still emits null ids, since no name is ever inferred")]
    public void An_account_free_tool_with_a_project_id_argument_still_emits_null_ids()
    {
        var generated = Generated(AccountFree, "Guid id, string projectId, string workspaceId");

        Assert.Equal(
            "__sp, __id, __uid, global::Neemle.ApiLite.McpAccountScopeClass.AccountFree, null, null, null, null",
            Stage(generated));
        Assert.Contains("\"projectId\"", generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the stage call follows the actor and every binding and precedes the action call")]
    [InlineData(AccountFree, "Guid id")]
    [InlineData(BoundOnProject, "Guid id, string projectId")]
    [InlineData(Resolved, "Guid id")]
    public void The_stage_call_precedes_the_action(string scope, string parameters)
    {
        var generated = Generated(scope, parameters);

        var actor = generated.IndexOf("global::Fixture.Actor.EnterUser(", StringComparison.Ordinal);
        var stage = generated.IndexOf("await AdmitAccount(", StringComparison.Ordinal);
        var action = generated.IndexOf("var __outcome = await new", StringComparison.Ordinal);
        var lastBinding = generated.LastIndexOf("Args.", stage, StringComparison.Ordinal);
        Assert.True(actor >= 0 && actor < lastBinding && lastBinding < stage && stage < action,
            $"actor {actor}, last binding {lastBinding}, stage {stage}, action {action}");
    }

    [Fact(DisplayName = "a Bound declaration naming neither a workspace nor a project argument is refused")]
    public void A_bound_tool_declaring_no_argument_is_a_build_error()
    {
        var run = McpAccountScopeClassificationTests.Run(McpAccountScopeClassificationTests.Fixture(
            "[McpAccountScope(McpAccountScopeClass.Bound)]", "Guid id, string projectId"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Bound needs TenantArg or ProjectArg", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "Resolved and AccountFree declarations carrying a workspace or project argument are refused")]
    [InlineData("McpAccountScopeClass.Resolved, Kind = ProjectOfKinds.WorkItem, IdArg = \"id\", ProjectArg = \"projectId\"", "Resolved carries no TenantArg or ProjectArg")]
    [InlineData("McpAccountScopeClass.Resolved, Kind = ProjectOfKinds.WorkItem, IdArg = \"id\", TenantArg = \"ws\"", "Resolved carries no TenantArg or ProjectArg")]
    [InlineData("McpAccountScopeClass.AccountFree, Reason = \"user-level\", ProjectArg = \"projectId\"", "AccountFree carries no TenantArg or ProjectArg")]
    [InlineData("McpAccountScopeClass.AccountFree, Reason = \"user-level\", TenantArg = \"ws\"", "AccountFree carries no TenantArg or ProjectArg")]
    public void A_declaration_carrying_an_argument_its_class_does_not_take_is_a_build_error(string arguments, string expected)
    {
        var run = McpAccountScopeClassificationTests.Run(McpAccountScopeClassificationTests.Fixture(
            $"[McpAccountScope({arguments})]", "Guid id, string projectId, string ws"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a TenantArg or ProjectArg that names no declared argument is refused by name, never skipped")]
    [InlineData("McpAccountScopeClass.Bound, ProjectArg = \"missing\"", "ProjectArg 'missing'")]
    [InlineData("McpAccountScopeClass.Bound, TenantArg = \"missing\"", "TenantArg 'missing'")]
    [InlineData("McpAccountScopeClass.Bound, TenantArg = \"ws\", ProjectArg = \"missing\"", "ProjectArg 'missing'")]
    public void A_scope_argument_that_is_not_declared_is_a_build_error(string arguments, string expected)
    {
        var run = McpAccountScopeClassificationTests.Run(McpAccountScopeClassificationTests.Fixture(
            $"[McpAccountScope({arguments})]", "Guid id, string ws"));

        var reported = Only(run.Diagnostics, "APILITE027");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host that declares no AdmitAccount member is refused, since an emitted tool could not reach the stage")]
    public void A_host_without_the_stage_member_is_refused()
    {
        var source = McpAccountScopeClassificationTests.Fixture(AccountFree)
            .Replace("Task<string?> AdmitAccount(", "Task<string?> NotTheMember(", StringComparison.Ordinal);

        var run = McpAccountScopeClassificationTests.Run(source);

        var reported = Only(run.Diagnostics, "APILITE007");
        Assert.Contains("AdmitAccount", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    private const string OptionalProject =
        "[McpAccountScope(McpAccountScopeClass.Bound, ProjectArg = \"projectId\", AbsentReason = \"nothing is read without it\")]";

    private const string AlternateResolved =
        "[McpAccountScope(McpAccountScopeClass.Resolved, Kind = ProjectOfKinds.SpecNode, IdArg = \"nodeId\")]";

    [Fact(DisplayName = "a Bound scope argument published optional, with no AbsentReason and no required alternative, is a build error naming the argument")]
    public void An_optional_bound_scope_argument_is_refused()
    {
        var run = McpAccountScopeClassificationTests.Run(McpAccountScopeClassificationTests.Fixture(
            BoundOnProject, "Guid id, string? projectId"));

        var reported = Only(run.Diagnostics, "APILITE028");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("projectId", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an optional scope argument that states what the action does without it is emitted, and still reaches the stage")]
    public void An_optional_scope_argument_with_an_absent_reason_is_emitted()
    {
        var generated = Generated(OptionalProject, "Guid id, string? projectId");

        Assert.Single(Stages(generated));
    }

    [Fact(DisplayName = "an AbsentReason beside a scope argument published required is refused, since no absent case exists to explain")]
    public void An_absent_reason_beside_a_required_scope_argument_is_refused()
    {
        var run = McpAccountScopeClassificationTests.Run(McpAccountScopeClassificationTests.Fixture(
            OptionalProject, "Guid id, string projectId"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("AbsentReason", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an optional project argument beside a required alternative id needs no AbsentReason, and both declarations reach the stage in declaration order before the action")]
    public void A_required_alternative_covers_the_optional_argument_and_both_reach_the_stage()
    {
        var generated = Generated(
            BoundOnProject + "\n" + AlternateResolved, "string nodeId, string? projectId");

        var stages = Stages(generated);
        Assert.Equal(2, stages.Count);
        Assert.Contains("McpAccountScopeClass.Bound, null, ", stages[0], StringComparison.Ordinal);
        Assert.Contains("McpAccountScopeClass.Resolved, null, null, \"spec_node\", ", stages[1], StringComparison.Ordinal);
        Assert.True(generated.LastIndexOf("await AdmitAccount(", StringComparison.Ordinal)
            < generated.IndexOf("var __outcome = await new", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a tool whose every scope argument is optional reaches the stage once per declared alternative, not once")]
    public void Every_declared_alternative_reaches_the_stage()
    {
        var generated = Generated(
            OptionalProject + "\n" + AlternateResolved, "string? nodeId, string? projectId");

        Assert.Equal(2, Stages(generated).Count);
    }

    [Fact(DisplayName = "an AccountFree declaration beside any other scope declaration is refused")]
    public void An_account_free_declaration_cannot_share_a_tool_with_another_scope()
    {
        var run = McpAccountScopeClassificationTests.Run(McpAccountScopeClassificationTests.Fixture(
            AccountFree + "\n" + BoundOnProject, "Guid id, string projectId"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("AccountFree stands alone", reported.GetMessage(), StringComparison.Ordinal);
    }

    private static Diagnostic Only(Diagnostic[] diagnostics, string id)
    {
        var reported = diagnostics.Where(d => d.Id == id).ToList();
        Assert.True(reported.Count == 1,
            $"expected exactly one {id}, got {reported.Count}: "
            + string.Join(" | ", diagnostics.Select(d => d.Id + ":" + d.GetMessage())));
        Assert.Equal(DiagnosticSeverity.Error, reported[0].Severity);
        return reported[0];
    }
}
