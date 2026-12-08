using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

public class McpAdmissionStageEmissionTests
{

    private const string TenantFree = "[McpTenancy(McpTenancyClass.TenantFree, Reason = \"user-level tool\")]";

    private const string BoundOnScope =
        "[McpTenancy(McpTenancyClass.Bound, ScopeArg = \"scopeId\")]";

    private const string BoundOnTenant =
        "[McpTenancy(McpTenancyClass.Bound, TenantArg = \"ws\")]";

    private const string Resolved =
        "[McpTenancy(McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = \"id\")]";

    // The stage lines of a generated tool, read from the code of the text only (a comment, a directive and a raw string
    // hold none). The arguments run to the closing parenthesis of the call, a string among them whole (it may hold a
    // semicolon), and a line counts when it returns the admission it bound. NonBacktracking reads the text once, so
    // the work follows its length; it has no back-reference, so the bound and the returned number are compared after.
    internal static class StageLine
    {
        private static readonly Regex Pattern = new(
            @"if \(await AdmitTenancy\((?<args>(?:""(?:[^""\\]|\\.)*""|[^;""])*?)\) is \{\s*\} "
            + @"__admission(?<bound>\d+)\)\s*\{\s*return __admission(?<returned>\d+);\s*\}",
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

        internal static IReadOnlyList<Match> Matches(string text) =>
        [
            .. Pattern.Matches(WithoutNonCode(text))
                .Where(m => m.Groups["bound"].Value == m.Groups["returned"].Value),
        ];
    }

    // The arguments of the call, on one line: the composer puts each on a line of its own once the call is long.
    private static string OneLine(string arguments) => Compact(arguments);

    private static string Generated(string scope, string parameters = "Guid id") =>
        McpTenancyClassificationTests.Run(McpTenancyClassificationTests.Fixture(scope, parameters)).Generated;

    private static string Stage(string generated)
    {
        var lines = StageLine.Matches(generated);
        Assert.True(lines.Count == 1, $"expected exactly one stage line, found {lines.Count} in:\n{generated}");
        return OneLine(lines[0].Groups["args"].Value);
    }

    private static List<string> Stages(string generated) =>
        [.. StageLine.Matches(generated).Select(x => OneLine(x.Groups["args"].Value))];

    private static string ConvertOf(string local) =>
        $"global::System.Convert.ToString({local}, global::System.Globalization.CultureInfo.InvariantCulture)";

    private static string LocalOf(string generated, string argument)
    {
        var match = Regex.Match(
            generated,
            $"var (?<read>__[a-z]\\d+) = [^\\n]*\"{argument}\"[^\\n]*\\n(\\s*if \\(\\k<read> is not \\{{\\s*\\}} (?<bound>__[a-z]\\d+)\\))?");
        Assert.True(match.Success, $"no binding for '{argument}' in:\n{generated}");
        return match.Groups["bound"].Success ? match.Groups["bound"].Value : match.Groups["read"].Value;
    }

    [Fact(DisplayName = "a Bound tool's stage line names its class and carries the declared scope argument's local, nothing else")]
    public void A_bound_tool_emits_the_stage_call_with_its_declared_scope_local()
    {
        var generated = Generated(BoundOnScope, "Guid id, string scopeId");

        var local = LocalOf(generated, "scopeId");
        Assert.Equal(
            Compact($"__sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.Bound, null, {ConvertOf(local)}, "
                + "null, null"),
            Stage(generated));
    }

    [Fact(DisplayName = "a Bound tool declaring a renamed tenant argument carries that local as the tenant and nothing as the scope")]
    public void A_bound_tool_emits_the_declared_tenant_local()
    {
        var generated = Generated(BoundOnTenant, "Guid id, string ws");

        var local = LocalOf(generated, "ws");
        Assert.Equal(
            Compact($"__sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.Bound, {ConvertOf(local)}, "
                + "null, null, null"),
            Stage(generated));
    }

    [Fact(DisplayName = "a Bound tool whose scope argument is a member of a body shape carries that member's local, not the body")]
    public void A_bound_tool_emits_the_nested_member_local()
    {
        var generated = Generated(OptionalScope, "ThingBody body");

        var local = LocalOf(generated, "scopeId");
        Assert.Equal(
            Compact($"__sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.Bound, null, {ConvertOf(local)}, "
                + "null, null"),
            Stage(generated));
        Assert.Contains($"new global::ScopeFixture.ThingBody(", generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Resolved tool's stage line carries its kind literal and its id argument's local")]
    public void A_resolved_tool_emits_the_kind_literal_and_the_id_local()
    {
        var generated = Generated(Resolved, "Guid id");

        var local = LocalOf(generated, "id");
        Assert.Equal(
            Compact($"__sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.Resolved, null, null, \"parcel\", "
                + ConvertOf(local)),
            Stage(generated));
    }

    [Fact(DisplayName = "an TenantFree tool's stage line carries the null literal for every id")]
    public void An_tenant_free_tool_emits_only_null_literals()
    {
        Assert.Equal(
            Compact("__sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.TenantFree, null, null, null, null"),
            Stage(Generated(TenantFree)));
    }

    [Fact(DisplayName = "an TenantFree tool that takes an argument named scopeId or tenantId still emits null ids, since no name is ever inferred")]
    public void An_tenant_free_tool_with_a_scope_id_argument_still_emits_null_ids()
    {
        var generated = Generated(TenantFree, "Guid id, string scopeId, string tenantId");

        Assert.Equal(
            Compact("__sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.TenantFree, null, null, null, null"),
            Stage(generated));
        Assert.Contains("\"scopeId\"", generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the stage call follows the actor and every binding and precedes the action call")]
    [InlineData(TenantFree, "Guid id")]
    [InlineData(BoundOnScope, "Guid id, string scopeId")]
    [InlineData(Resolved, "Guid id")]
    public void The_stage_call_precedes_the_action(string scope, string parameters)
    {
        var generated = Generated(scope, parameters);

        var actor = generated.IndexOf("global::Fixture.Actor.EnterUser(", StringComparison.Ordinal);
        var stage = generated.IndexOf("await AdmitTenancy(", StringComparison.Ordinal);
        var action = generated.IndexOf("var __outcome = await new", StringComparison.Ordinal);
        var lastBinding = generated.LastIndexOf("Args.", stage, StringComparison.Ordinal);
        Assert.True(actor >= 0 && actor < lastBinding && lastBinding < stage && stage < action,
            $"actor {actor}, last binding {lastBinding}, stage {stage}, action {action}");
    }

    [Fact(DisplayName = "a Bound declaration naming neither a tenant nor a scope argument is refused")]
    public void A_bound_tool_declaring_no_argument_is_a_build_error()
    {
        var run = McpTenancyClassificationTests.Run(McpTenancyClassificationTests.Fixture(
            "[McpTenancy(McpTenancyClass.Bound)]", "Guid id, string scopeId"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Bound needs TenantArg or ScopeArg", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "Resolved and TenantFree declarations carrying a tenant or scope argument are refused")]
    [InlineData("McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = \"id\", ScopeArg = \"scopeId\"", "Resolved carries no TenantArg or ScopeArg")]
    [InlineData("McpTenancyClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = \"id\", TenantArg = \"ws\"", "Resolved carries no TenantArg or ScopeArg")]
    [InlineData("McpTenancyClass.TenantFree, Reason = \"user-level\", ScopeArg = \"scopeId\"", "TenantFree carries no TenantArg or ScopeArg")]
    [InlineData("McpTenancyClass.TenantFree, Reason = \"user-level\", TenantArg = \"ws\"", "TenantFree carries no TenantArg or ScopeArg")]
    public void A_declaration_carrying_an_argument_its_class_does_not_take_is_a_build_error(string arguments, string expected)
    {
        var run = McpTenancyClassificationTests.Run(McpTenancyClassificationTests.Fixture(
            $"[McpTenancy({arguments})]", "Guid id, string scopeId, string ws"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a TenantArg or ScopeArg that names no declared argument is refused by name, never skipped")]
    [InlineData("McpTenancyClass.Bound, ScopeArg = \"missing\"", "ScopeArg 'missing'")]
    [InlineData("McpTenancyClass.Bound, TenantArg = \"missing\"", "TenantArg 'missing'")]
    [InlineData("McpTenancyClass.Bound, TenantArg = \"ws\", ScopeArg = \"missing\"", "ScopeArg 'missing'")]
    public void A_scope_argument_that_is_not_declared_is_a_build_error(string arguments, string expected)
    {
        var run = McpTenancyClassificationTests.Run(McpTenancyClassificationTests.Fixture(
            $"[McpTenancy({arguments})]", "Guid id, string ws"));

        var reported = Only(run.Diagnostics, "APILITE027");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains(expected, reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a host that declares no AdmitTenancy member is refused, since an emitted tool could not reach the stage")]
    public void A_host_without_the_stage_member_is_refused()
    {
        var source = McpTenancyClassificationTests.Fixture(TenantFree)
            .Replace("Task<string?> AdmitTenancy(", "Task<string?> NotTheMember(", StringComparison.Ordinal);

        var run = McpTenancyClassificationTests.Run(source);

        var reported = Only(run.Diagnostics, "APILITE007");
        Assert.Contains("AdmitTenancy", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    private const string OptionalScope =
        "[McpTenancy(McpTenancyClass.Bound, ScopeArg = \"scopeId\", AbsentReason = \"nothing is read without it\")]";

    private const string AlternateResolved =
        "[McpTenancy(McpTenancyClass.Resolved, Kind = ResolvableKinds.Page, IdArg = \"nodeId\")]";

    [Fact(DisplayName = "a Bound scope argument published optional, with no AbsentReason and no required alternative, is a build error naming the argument")]
    public void An_optional_bound_scope_argument_is_refused()
    {
        var run = McpTenancyClassificationTests.Run(McpTenancyClassificationTests.Fixture(
            BoundOnScope, "Guid id, string? scopeId"));

        var reported = Only(run.Diagnostics, "APILITE028");
        Assert.Contains("thing.update", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("scopeId", reported.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("ThingUpdateTool", run.Generated, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an optional scope argument that states what the action does without it is emitted, and still reaches the stage")]
    public void An_optional_scope_argument_with_an_absent_reason_is_emitted()
    {
        var generated = Generated(OptionalScope, "Guid id, string? scopeId");

        Assert.Single(Stages(generated));
    }

    [Fact(DisplayName = "an AbsentReason beside a scope argument published required is refused, since no absent case exists to explain")]
    public void An_absent_reason_beside_a_required_scope_argument_is_refused()
    {
        var run = McpTenancyClassificationTests.Run(McpTenancyClassificationTests.Fixture(
            OptionalScope, "Guid id, string scopeId"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("AbsentReason", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an optional scope argument beside a required alternative id needs no AbsentReason, and both declarations reach the stage in declaration order before the action")]
    public void A_required_alternative_covers_the_optional_argument_and_both_reach_the_stage()
    {
        var generated = Generated(
            BoundOnScope + "\n" + AlternateResolved, "string nodeId, string? scopeId");

        var stages = Stages(generated);
        Assert.Equal(2, stages.Count);
        Assert.Contains(Compact("McpTenancyClass.Bound, null, "), stages[0], StringComparison.Ordinal);
        Assert.Contains(
            Compact("McpTenancyClass.Resolved, null, null, \"page\", "), stages[1], StringComparison.Ordinal);
        Assert.True(generated.LastIndexOf("await AdmitTenancy(", StringComparison.Ordinal)
            < generated.IndexOf("var __outcome = await new", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a tool whose every scope argument is optional reaches the stage once per declared alternative, not once")]
    public void Every_declared_alternative_reaches_the_stage()
    {
        var generated = Generated(
            OptionalScope + "\n" + AlternateResolved, "string? nodeId, string? scopeId");

        Assert.Equal(2, Stages(generated).Count);
    }

    [Fact(DisplayName = "an TenantFree declaration beside any other scope declaration is refused")]
    public void An_tenant_free_declaration_cannot_share_a_tool_with_another_scope()
    {
        var run = McpTenancyClassificationTests.Run(McpTenancyClassificationTests.Fixture(
            TenantFree + "\n" + BoundOnScope, "Guid id, string scopeId"));

        var reported = Only(run.Diagnostics, "APILITE026");
        Assert.Contains("TenantFree stands alone", reported.GetMessage(), StringComparison.Ordinal);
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
