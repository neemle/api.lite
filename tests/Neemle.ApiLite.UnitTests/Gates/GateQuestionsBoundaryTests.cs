using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class GateQuestionsBoundaryTests
{
    private static readonly Regex Wire = new(
        @"HttpContext|^ctx$|^Ctx$|IResult|^Results$|ExecuteAsync|StatusCode|^[1-5]\d\d$|Forbidden|Unauthorized|"
        + @"Request|RouteValues|RouteBinding|EndpointEmit|EndpointAction|ApiLiteBindings|ApiHelpers|"
        + @"ToolError|McpWire|McpArgs|McpTool|TypedResults|^Response$|WriteAsync|NotFound|CallToolResult");

    private static readonly Regex Building = new(
        "^(Chain|Question|ParentOf|Methods|AuditDeclaration|AuditParameterKind|Stamp|Of)$|"
        + "HasPermissionAsync|IAuthorizer");

    private static readonly string[] Written =
    [
        "\"AdmitAsync\"", "\"Authenticate\"", "\"Count\"", "\"Default\"", "\"ExecuteAsync\"", "\"Float\"",
        "\"Forbidden\"", "\"GetRequiredService\"", "\"InSet\"", "\"Integer\"", "\"InvariantCulture\"",
        "\"IsFinite\"", "\"IsFormat\"", "\"IsNullOrEmpty\"", "\"IsPadded\"", "\"Json\"", "\"Length\"",
        "\"Map\" + a.Verb", "\"OkStatusCode\"", "\"Query\"", "\"Request\"", "\"RequestServices\"",
        "\"RouteValues\"", "\"Select\"", "\"StatesDate\"", "\"Text\"", "\"ToList\"", "\"ToResult\"",
        "\"ToString\"", "\"TryGetValue\"", "\"TryParse\"", "\"Unanswered\"", "\"Unauthorized\"",
        "\"Value\"", "\"WithMetadata\"", "a.Name", "ok", "style",
    ];

    private static string[] Members(string code) =>
        CSharpSyntaxTree.ParseText(code).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Member" })
            .Select(i => i.ArgumentList.Arguments[0].Expression.ToString())
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

    private static string Read(string file) =>
        File.ReadAllText(LibraryTree.Path("src", "Neemle.ApiLite.Generator", file));

    private static string[] Named(Regex watched, string code) =>
        CSharpSyntaxTree.ParseText(code).GetRoot().DescendantTokens()
            .Where(t => t.IsKind(SyntaxKind.IdentifierToken) || t.IsKind(SyntaxKind.StringLiteralToken)
                || t.IsKind(SyntaxKind.NumericLiteralToken) || t.IsKind(SyntaxKind.InterpolatedStringTextToken)
                || t.IsKind(SyntaxKind.SingleLineRawStringLiteralToken)
                || t.IsKind(SyntaxKind.MultiLineRawStringLiteralToken))
            .Select(t => t.ValueText)
            .Where(text => watched.IsMatch(text))
            .Distinct()
            .ToArray();

    [Theory(DisplayName = "[APIL-218] the gate builder names no HTTP result, status code, tool error or argument "
        + "reader of either wire")]
    [InlineData("GateQuestions.cs")]
    [InlineData("GateSource.cs")]
    public void The_builder_knows_no_wire(string file) => Assert.Empty(Named(Wire, Read(file)));

    [Theory(DisplayName = "[APIL-218] a wire name is seen in the builder however it is written")]
    [InlineData("class P { void A() { x.ExecuteAsync(ctx); } }", "ExecuteAsync ctx")]
    [InlineData("class P { object A() => Results.Text(\"a\", null, 403); }", "Results 403")]
    [InlineData("class P { object A(HttpContext c) => ToolError(McpArgs.TryGuid); }",
        "HttpContext ToolError McpArgs")]
    [InlineData("class P { string A = \"Neemle.ApiLite.ApiHelpers\"; }", "Neemle.ApiLite.ApiHelpers")]
    [InlineData("class P { object A() => TypedResults.NotFound(); }", "TypedResults NotFound")]
    [InlineData("class P { void A() { x.Response.WriteAsync(\"a\"); } }", "Response WriteAsync")]
    [InlineData("class P { object A(CallToolResult r) => r; }", "CallToolResult")]
    [InlineData("class P { string A = \"\"\"Neemle.ApiLite.McpWire\"\"\"; }", "Neemle.ApiLite.McpWire")]
    public void Every_wire_name_is_seen(string code, string names) =>
        Assert.Equal(names, string.Join(" ", Named(Wire, code)));

    [Fact(DisplayName = "[APIL-218] the REST writer builds no gate, parent, facts, permission or denial-audit call "
        + "of its own and takes them from the one builder, in the builder's order")]
    public void The_rest_writer_builds_none_of_the_calls()
    {
        var code = Read("EndpointEmit.cs");

        Assert.Empty(Named(Building, code));
        Assert.Contains("GateQuestions.InOrder(Gates(b, a), [Admission(b)], Permission(b, a))", code,
            StringComparison.Ordinal);
        Assert.Contains("GateQuestions.Gate(", code, StringComparison.Ordinal);
        Assert.Contains("GateQuestions.Permission(", code, StringComparison.Ordinal);
        Assert.Contains("GateQuestions.FactsOf(", code, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-218] every member the REST writer puts into an endpoint is one of its own, so a call "
        + "to a host method cannot be written there unseen")]
    public void The_rest_writer_calls_no_member_but_its_own() =>
        Assert.Equal(Written.Order(StringComparer.Ordinal), Members(Read("EndpointEmit.cs")));

    [Theory(DisplayName = "[APIL-218] a host call written into the REST writer adds a member that is not listed, "
        + "whether it is spelt out or read from a declaration")]
    [InlineData("class P { object A() => Service(\"H.Trail\").Member(\"Record\").Call().Await(); }", "\"Record\"")]
    [InlineData("class P { object A() => Service(s).Member(hook.Audit!.Method).Call(); }", "hook.Audit!.Method")]
    public void A_host_call_is_an_unlisted_member(string code, string member)
    {
        Assert.Equal([member], Members(code));
        Assert.DoesNotContain(member, Written);
    }

    [Theory(DisplayName = "[APIL-218] a call of the builder's kind written elsewhere is seen")]
    [InlineData("class P { object A() => Cs.Id(a).Member(model.Methods.ParentOf); }", "Methods ParentOf")]
    [InlineData("class P { object A() => x.Member(\"HasPermissionAsync\"); }", "HasPermissionAsync")]
    [InlineData("class P { object A() => Service(\"Neemle.ApiLite.IAuthorizer\"); }", "Neemle.ApiLite.IAuthorizer")]
    [InlineData("class P { object A() => Global(f).Member(\"Of\"); }", "Of")]
    [InlineData("class P { object A(ModelHookPlan hook) => hook.Question ?? hook.Chain[0]; }", "Question Chain")]
    public void Every_building_name_is_seen(string code, string names) =>
        Assert.Equal(names, string.Join(" ", Named(Building, code)));
}
