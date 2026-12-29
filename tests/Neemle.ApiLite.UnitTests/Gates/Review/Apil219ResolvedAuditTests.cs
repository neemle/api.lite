// Reviewer-authored test, admitted with its source unchanged; one analyzer rule is off for the file. Provenance:
// item APIL-219, pass FULL, round 2.
#pragma warning disable xUnit2031
using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Apil219ResolvedAuditTests
{
    [Fact]
    public void Resolved_permission_and_denial_use_the_resolved_model_id()
    {
        const string marker =
            "[McpTool(\"permission.resolved\"";

        var source = McpGoldenSource.Text.Replace(
            marker,
            "[AuditPermissionDenial(\"item\", \"write\")]\n" + marker,
            StringComparison.Ordinal);

        Assert.NotEqual(McpGoldenSource.Text, source);

        var compilation = GeneratorCompileHarness.Compile(
            "Apil219ResolvedAudit",
            source,
            McpGoldenReferences.All(),
            uniqueName: false);

        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));

        var rest = GeneratorCompileHarness.Run(
            compilation, new ApiGenerator());

        Assert.Empty(rest.Diagnostics);

        var run = GeneratorCompileHarness.Run(
            compilation,
            new McpToolGenerator(),
            new ValidationGenerator(),
            new JsonCodecGenerator());

        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(run.Diagnostics);
        Assert.Empty(run.Output.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));

        var generated = run.Text("ApiLite.McpTools.g.cs");
        Assert.NotEmpty(generated);

        var root = GeneratorCompileHarness.Parse(generated).GetRoot();

        var action = Assert.Single(root.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Where(i => Name(i) == "PermissionResolved"));

        var wrapper = action.Ancestors()
            .OfType<MethodDeclarationSyntax>()
            .First();

        var calls = wrapper.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .ToArray();

        InvocationExpressionSyntax One(string name) =>
            Assert.Single(calls.Where(i => Name(i) == name));

        var resolve = One("ResolveTenant");
        var gate = One("CanAccessTenant");
        var admission = One("AdmitAsync");
        var permission = One("TenantPermission");

        var audit = Assert.Single(calls.Where(i =>
            Name(i) == "Record"
            && i.ArgumentList.Arguments.Any(a =>
                a.Expression is LiteralExpressionSyntax literal
                && literal.Token.ValueText == "write")));

        Assert.True(resolve.SpanStart < gate.SpanStart);
        Assert.True(gate.SpanStart < admission.SpanStart);
        Assert.True(admission.SpanStart < permission.SpanStart);
        Assert.True(permission.SpanStart < audit.SpanStart);
        Assert.True(audit.SpanStart < action.SpanStart);

        Assert.Equal("__uid", Argument(gate, 0));
        Assert.Equal("__rs0.Value", Argument(gate, 1));

        Assert.Equal("__uid", Argument(permission, 0));
        Assert.Equal("__rs0.Value", Argument(permission, 1));
        Assert.Equal("\"items.write\"", Argument(permission, 2));

        Assert.Equal("__uid", Argument(audit, 0));
        Assert.Equal("\"item\"", Argument(audit, 1));
        Assert.Equal("\"write\"", Argument(audit, 3));
        Assert.Equal("__rs0.Value", Argument(audit, 4));

        var denied = audit.Ancestors()
            .OfType<IfStatementSyntax>()
            .First();

        Assert.Contains("__granted0", denied.Condition.ToString());

        Assert.Contains(
            denied.Statement.DescendantNodes()
                .OfType<ReturnStatementSyntax>(),
            statement => statement.SpanStart > audit.SpanStart
                && statement.ToString().Contains(
                    "\"Forbidden\"", StringComparison.Ordinal));
    }

    private static string? Name(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax access
            ? access.Name.Identifier.ValueText
            : null;

    private static string Argument(
        InvocationExpressionSyntax invocation, int index) =>
        invocation.ArgumentList.Arguments[index].Expression.ToString();
}
