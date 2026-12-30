using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-198: what the stage-emission tests of the removed host admission hook pinned, over the declared form: the
// generated wrapper of a tool asks the declared models' questions (Resolve, Reach, ParentOf) in the
// order the declarations give, each fed by the local of the argument the declaration names, and only after the
// arguments are read and before the admission stage and the action. The text is read with its white space removed.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class PortedStageEmissionTests
{
    private static readonly Regex Question = new(
        @"\.(TenantResolve|CanAccessTenant|CanAccessScope|ScopeTenantId)\(", RegexOptions.CultureInvariant);

    private static string Wrapper(string attributes, string parameters, string before = "")
    {
        var built = PortedAccessClassificationTests.Compile(attributes, parameters, before);
        Assert.DoesNotContain(built.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("t.x", built.Tools, StringComparison.Ordinal);
        return GeneratorCompileHarness.Unspaced(ModelMcpRun.Wrapper(built, "t.x"))
            .Replace("global::", "", StringComparison.Ordinal);
    }

    // The local a tool argument is bound to: the unwrapped binding when the argument is required, else the raw read.
    private static string LocalOf(string text, string argument)
    {
        var match = Regex.Match(
            text, $"var(?<read>__k\\d+)=[^;]*\"{argument}\"\\);(?:if\\(\\k<read>isnot\\{{\\}}(?<bound>__b\\d+)\\))?");
        Assert.True(match.Success, $"no binding for '{argument}' in:\n{text}");
        return match.Groups["bound"].Success ? match.Groups["bound"].Value : match.Groups["read"].Value;
    }

    private static string[] Questions(string text) =>
        [.. Question.Matches(text).Select(m => m.Groups[1].Value)];

    private static string ConvertOf(string local) =>
        $"Convert.ToString({local},System.Globalization.CultureInfo.InvariantCulture)";

    // The name of the removed host hook, written in two parts: the rows below assert that no wrapper names it.
    private const string RemovedHook = "Admit" + "Tenancy";

    private const string Ws = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"ws\")]";

    private const string Scope = "[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"scopeId\")]";

    private const string Unscoped = "[McpAccess(McpAccessClass.Unscoped, Reason = \"user-level tool\")]";

    private const string Resolved =
        "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"id\")]";

    private const string OptionalScope =
        "[McpAccess(McpAccessClass.Bound, Model = \"scopeId\", Arg = \"scopeId\", "
        + "AbsentReason = \"nothing is read without it\")]";

    private const string AlternateResolved =
        "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Page, IdArg = \"nodeId\")]";

    [Fact(DisplayName = "[APIL-198] a Bound tool asks one Reach question, about the declared argument's local and "
        + "nothing else, then reads the parent")]
    public void A_bound_tool_asks_reach_about_its_declared_scope_local()
    {
        var text = Wrapper(Scope, "Guid id, Guid scopeId");

        var local = LocalOf(text, "scopeId");
        Assert.Contains(ConvertOf(local), text, StringComparison.Ordinal);
        Assert.DoesNotContain(ConvertOf(LocalOf(text, "id")), text, StringComparison.Ordinal);
        Assert.Equal(["CanAccessScope", "ScopeTenantId"], Questions(text));
        Assert.Contains(".CanAccessScope(__uid,__m0.Value)", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-198] a Bound tool declaring a renamed argument asks about that argument's local")]
    public void A_bound_tool_asks_reach_about_the_declared_tenant_local()
    {
        var text = Wrapper(Ws, "Guid id, Guid ws");

        var local = LocalOf(text, "ws");
        Assert.Contains(ConvertOf(local), text, StringComparison.Ordinal);
        Assert.DoesNotContain(ConvertOf(LocalOf(text, "id")), text, StringComparison.Ordinal);
        Assert.Equal(["CanAccessTenant"], Questions(text));
        Assert.Contains(".CanAccessTenant(__uid,__m0.Value)", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-198] a Bound tool whose argument is a member of a body shape asks about that member's "
        + "local, not the body")]
    public void A_bound_tool_asks_reach_about_the_nested_member_local()
    {
        var text = Wrapper(OptionalScope, "ThingBody body", "public sealed record ThingBody(string? Name, string? ScopeId);\n");

        var local = LocalOf(text, "scopeId");
        Assert.Contains(ConvertOf(local), text, StringComparison.Ordinal);
        Assert.Equal(["CanAccessScope", "ScopeTenantId"], Questions(text));
        Assert.Contains("newMm.ThingBody(", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-198] a Resolved tool resolves the kind literal and its id argument's local, then asks "
        + "Reach about what was resolved")]
    public void A_resolved_tool_resolves_the_kind_literal_and_the_id_local()
    {
        var text = Wrapper(Resolved, "Guid id");

        var local = LocalOf(text, "id");
        Assert.Contains($".TenantResolve(\"parcel\",System.{ConvertOf(local)}??\"\")", text, StringComparison.Ordinal);
        Assert.Contains(".CanAccessTenant(__uid,__rs0.Value)", text, StringComparison.Ordinal);
        Assert.Equal(["TenantResolve", "CanAccessTenant"], Questions(text));
    }

    [Fact(DisplayName = "[APIL-198] an Unscoped tool that takes an argument named scopeId or tenantId still asks no "
        + "question, since no name is ever inferred")]
    public void An_unscoped_tool_with_a_scope_id_argument_asks_nothing()
    {
        var text = Wrapper(Unscoped, "Guid id, string scopeId, string tenantId");

        Assert.Empty(Questions(text));
        Assert.DoesNotContain("MmAccess", text, StringComparison.Ordinal);
        Assert.Contains("\"scopeId\"", text, StringComparison.Ordinal);
        Assert.Contains("\"tenantId\"", text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-198] the questions follow the actor and every argument binding and precede the "
        + "admission stage, which precedes the action call")]
    [InlineData(Unscoped, "Guid id", false)]
    [InlineData(Scope, "Guid id, Guid scopeId", true)]
    [InlineData(Resolved, "Guid id", true)]
    public void The_questions_precede_the_stage_and_the_action(string attributes, string parameters, bool asks)
    {
        var text = Wrapper(attributes, parameters);

        var actor = text.IndexOf("if(__uid==System.Guid.Empty)", StringComparison.Ordinal);
        var stage = text.IndexOf(".AdmitAsync(", StringComparison.Ordinal);
        var action = text.IndexOf("Mm.T().X(", StringComparison.Ordinal);
        var lastBinding = text.LastIndexOf("McpArgs.", stage, StringComparison.Ordinal);
        var first = Question.Match(text);
        Assert.Equal(asks, first.Success);
        var ordered = new List<int> { actor, lastBinding };
        if (asks) ordered.Add(first.Index);
        ordered.AddRange([stage, action]);
        Assert.True(ordered.All(i => i >= 0) && ordered.SequenceEqual(ordered.Order()),
            $"actor, last binding, first question, stage, action: {string.Join(", ", ordered)}");
        Assert.Single(text.Split(".AdmitAsync(").Skip(1));
    }

    [Fact(DisplayName = "[APIL-198] an optional argument that states what the action does without it is emitted, asks "
        + "one Reach question when it is given, and still reaches the stage once")]
    public void An_optional_argument_with_an_absent_reason_is_emitted_and_asks_when_given()
    {
        var text = Wrapper(OptionalScope, "Guid id, string? scopeId");

        Assert.Equal(["CanAccessScope", "ScopeTenantId"], Questions(text));
        Assert.Contains("if(__m0isnotnull){", text, StringComparison.Ordinal);
        Assert.Single(text.Split(".CanAccessScope(").Skip(1));
        Assert.Single(text.Split(".AdmitAsync(").Skip(1));
    }

    [Fact(DisplayName = "[APIL-198] an optional argument beside a required alternative id needs no AbsentReason: "
        + "the questions follow the declarations (Resolve first, then each in turn) and all precede the stage and the "
        + "action")]
    public void A_required_alternative_covers_the_optional_argument_and_both_ask_in_declaration_order()
    {
        var text = Wrapper(Scope + "\n" + AlternateResolved, "string nodeId, string? scopeId");

        Assert.Equal(["TenantResolve", "CanAccessScope", "ScopeTenantId", "CanAccessTenant"], Questions(text));
        Assert.Contains(".TenantResolve(\"page\",", text, StringComparison.Ordinal);
        var last = text.LastIndexOf(".CanAccessTenant(", StringComparison.Ordinal);
        var stage = text.IndexOf(".AdmitAsync(", StringComparison.Ordinal);
        var action = text.IndexOf("Mm.T().X(", StringComparison.Ordinal);
        Assert.True(0 < last && last < stage && stage < action, $"{last}, {stage}, {action}");
    }

    [Fact(DisplayName = "[APIL-198] a tool whose every model argument is optional asks once per declared "
        + "alternative that is given, in declaration order, not once")]
    public void Every_declared_alternative_asks_when_given()
    {
        var text = Wrapper(
            OptionalScope + "\n[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"nodeId\", "
            + "AbsentReason = \"or without this\")]", "string? nodeId, string? scopeId");

        Assert.Equal(["CanAccessScope", "ScopeTenantId", "CanAccessTenant"], Questions(text));
        // The stage is asked once per alternative that is given, and once for a call that gives none.
        Assert.Equal(3, text.Split(".AdmitAsync(").Length - 1);
    }

    [Theory(DisplayName = "[APIL-198] the declared class decides what is emitted: Bound asks Reach and reads the "
        + "parent, Resolved resolves then asks Reach, Unscoped asks nothing")]
    [InlineData("Bound", "Guid id, Guid scopeId", "CanAccessScope|ScopeTenantId")]
    [InlineData("Resolved", "Guid id", "TenantResolve|CanAccessTenant")]
    [InlineData("Unscoped", "Guid id", "")]
    public void Each_class_emits_its_own_questions(string kind, string parameters, string expected)
    {
        var attributes = kind switch { "Bound" => Scope, "Resolved" => Resolved, _ => Unscoped };

        var text = Wrapper(attributes, parameters);

        Assert.Equal(expected, string.Join("|", Questions(text)));
        Assert.DoesNotContain(RemovedHook, text, StringComparison.Ordinal);
        Assert.Single(text.Split(".AdmitAsync(").Skip(1));
    }
}
