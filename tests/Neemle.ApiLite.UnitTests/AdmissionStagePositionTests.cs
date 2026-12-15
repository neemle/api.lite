using System.Reflection;
using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class AdmissionStagePositionTests
{
    internal const string StageStatement =
        "if (!await ctx.RequestServices.GetRequiredService<global::Neemle.ApiLite.IAdmissionStage>()"
        + ".AdmitAsync(ctx)) "
        + "{ if (global::Neemle.ApiLite.AdmissionRefusal.Unanswered(ctx)) "
        + "{ await global::Neemle.ApiLite.ApiHelpers.Forbidden().ExecuteAsync(ctx); } return; }";

    private sealed record Shape(string Name, string Route, int HookBlocks, bool Permission, bool Authorized);

    private sealed record EmittedDelegate(string Route, ParenthesizedLambdaExpressionSyntax Lambda, BlockSyntax Body);

    private static readonly Shape[] Shapes =
    [
        new("tenant", "/api/v1/tenants/{tenantId}/tenant-gated", 1, true, true),
        new("scope", "/api/v1/scopes/{scopeId}/scope-gated", 1, true, true),
        new("user", "/api/v1/fixture-user/user-level", 0, false, true),
        new("skip", "/api/v1/tenants/{tenantId}/skip-gated", 0, true, true),
        new("anonymous", "/api/v1/public/anonymous", 0, false, false),
        new("tenant-owner", "/api/v1/owned/{tenantId}/owner-gated", 1, false, true),
        new("tenant-member", "/api/v1/members/{tenantId}/member-gated", 1, false, true),
        new("tenant-owner-or-permission", "/api/v1/either/{tenantId}/owner-or-permission-gated", 1, false, true),
        new("scope-mutate", "/api/v1/mutable/{scopeId}/mutate-gated", 1, false, true),
    ];

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "fixture.create")]

        namespace StagePositionFixture;

        public static class Reached
        {
            public static int Count;
        }

        [ApiController("tenants/{tenantId}")]
        public sealed class TenantController
        {
            [Get("tenant-gated")]
            [RequirePermission("fixture.read")]
            public Task<IResult> Gated(Guid tenantId) { Reached.Count++; return Task.FromResult(Results.Text("ran")); }
        }

        [ApiController("scopes/{scopeId}")]
        public sealed class ScopeController
        {
            [Get("scope-gated")]
            [RequirePermission("fixture.read")]
            public Task<IResult> Gated(Guid scopeId) { Reached.Count++; return Task.FromResult(Results.Text("ran")); }
        }

        [ApiController("fixture-user")]
        public sealed class UserController
        {
            [Get("user-level")]
            [Authorize]
            public Task<IResult> Level() { Reached.Count++; return Task.FromResult(Results.Text("ran")); }
        }

        [ApiController("tenants/{tenantId}", SkipResourceGates = true)]
        public sealed class SkipController
        {
            [Get("skip-gated")]
            [RequirePermission("fixture.create")]
            public Task<IResult> Gated(Guid tenantId) { Reached.Count++; return Task.FromResult(Results.Text("ran")); }
        }

        [ApiController("public")]
        public sealed class PublicController
        {
            [Get("anonymous")]
            public Task<IResult> Open() { Reached.Count++; return Task.FromResult(Results.Text("ran")); }
        }

        [ApiController("owned/{tenantId}")]
        public sealed class OwnerController
        {
            [Get("owner-gated")]
            [Authorize]
            [RequireTenantOwner]
            public Task<IResult> Gated(Guid tenantId) { Reached.Count++; return Task.FromResult(Results.Text("ran")); }
        }

        [ApiController("members/{tenantId}")]
        public sealed class MemberController
        {
            [Get("member-gated")]
            [Authorize]
            [RequireTenantMember]
            public Task<IResult> Gated(Guid tenantId) { Reached.Count++; return Task.FromResult(Results.Text("ran")); }
        }

        [ApiController("either/{tenantId}")]
        public sealed class OwnerOrPermissionController
        {
            [Get("owner-or-permission-gated")]
            [Authorize]
            [RequireTenantOwnerOrPermission("fixture.read")]
            public Task<IResult> Gated(Guid tenantId) { Reached.Count++; return Task.FromResult(Results.Text("ran")); }
        }

        [ApiController("mutable/{scopeId}")]
        public sealed class MutateController
        {
            [Get("mutate-gated")]
            [Authorize]
            [RequireScopeMutate]
            public Task<IResult> Gated(Guid scopeId) { Reached.Count++; return Task.FromResult(Results.Text("ran")); }
        }
        """;

    private const string BoundTypes = """
        namespace Fixture
        {
            public static class Actor
            {
                public static System.IDisposable EnterUser(System.Guid userId) => new Scope();

                private sealed class Scope : System.IDisposable
                {
                    public void Dispose() { }
                }
            }

            public sealed class UniqueViolation : System.Exception { }
        }
        """;

    private static readonly Lazy<GeneratorCompileHarness.Outcome> Generated = new(Generate);

    private static readonly Lazy<Assembly> Loaded = new(() => GeneratorCompileHarness.EmitAndLoad(Generated.Value));

    private static GeneratorCompileHarness.Outcome Generate()
    {
        var outcome = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "StagePositionFixture_" + Guid.NewGuid().ToString("N"),
                [
                    GeneratorCompileHarness.Parse(Source), GeneratorCompileHarness.Parse(BoundTypes),
                    GeneratorCompileHarness.Parse(TenantDeclarations.Owning),
                ],
                GeneratorCompileHarness.PlatformReferences(), nullable: false),
            BuildProperties.WithActorAndUniqueCatch,
            new ApiGenerator());
        Assert.DoesNotContain(outcome.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return outcome;
    }

    private static List<EmittedDelegate> Delegates()
    {
        var root = CSharpSyntaxTree.ParseText(Generated.Value.Text("ApiLite.Endpoints.g.cs")).GetRoot();
        var found = new List<EmittedDelegate>();
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            var arguments = call.ArgumentList.Arguments;
            if (call.Expression is not MemberAccessExpressionSyntax member
                || !member.Name.Identifier.Text.StartsWith("Map", StringComparison.Ordinal)
                || arguments.Count != 2
                || arguments[0].Expression is not LiteralExpressionSyntax route
                || arguments[1].Expression is not ParenthesizedLambdaExpressionSyntax { Body: BlockSyntax body } lambda)
                continue;
            found.Add(new EmittedDelegate(route.Token.ValueText, lambda, body));
        }
        return found;
    }

    private static string Normal(SyntaxNode node) => node.WithoutTrivia().NormalizeWhitespace().ToString();

    private static bool IsAdmit(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "AdmitAsync" };

    private static int IndexWhere(SyntaxList<StatementSyntax> statements, Func<StatementSyntax, bool> predicate)
    {
        for (var i = 0; i < statements.Count; i++)
            if (predicate(statements[i])) return i;
        return -1;
    }

    private static bool ReadsAHookId(StatementSyntax statement) => statement.DescendantTokens().Any(
        t => t.ValueText.StartsWith("__tenantId", StringComparison.Ordinal)
            || t.ValueText.StartsWith("__scopeId", StringComparison.Ordinal));

    private static bool Declares(StatementSyntax statement, string name) =>
        statement is LocalDeclarationStatementSyntax local
        && local.Declaration.Variables.Any(v => v.Identifier.Text == name);

    public static TheoryData<string> ShapeNames()
    {
        var data = new TheoryData<string>();
        foreach (var shape in Shapes) data.Add(shape.Name);
        return data;
    }

    [Fact(DisplayName = "the fixture compiles through the generator and every emitted endpoint delegate is one of the "
                        + "intended shapes, none missing and none extra")]
    public void The_fixture_emits_exactly_its_shapes()
    {
        Assert.NotNull(Loaded.Value);

        var delegates = Delegates();

        Assert.Equal(
            Shapes.Select(s => s.Route).Order(StringComparer.Ordinal),
            delegates.Select(d => d.Route).Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "in the generated delegate the admission stage is exactly one direct statement, textually the one "
                          + "line, after the authentication refusal and every tenant hook, before the permission gate and "
                          + "the controller construction, and first for an anonymous action")]
    [MemberData(nameof(ShapeNames))]
    public void The_stage_statement_sits_once_at_its_place(string shapeName)
    {
        var shape = Shapes.Single(s => s.Name == shapeName);
        var delegateOf = Assert.Single(Delegates(), d => d.Route == shape.Route);
        var statements = delegateOf.Body.Statements;
        var expected = Normal(SyntaxFactory.ParseStatement(StageStatement));

        Assert.Equal(1, delegateOf.Lambda.DescendantNodes().OfType<InvocationExpressionSyntax>().Count(IsAdmit));
        var stageAt = Assert.Single(Enumerable.Range(0, statements.Count), i => Normal(statements[i]) == expected);

        var uidAt = IndexWhere(statements, s => Declares(s, "__uid"));
        var unauthorizedAt = IndexWhere(
            statements, s => s is IfStatementSyntax { Condition: { } c } && c.ToString() == "__uid is null");
        var hooks = statements.Count(s => s is LocalDeclarationStatementSyntax local && local.Declaration.Variables.Any(
            v => v.Identifier.Text.StartsWith("__", StringComparison.Ordinal)
                && v.Identifier.Text.EndsWith("Access", StringComparison.Ordinal)));
        var permissionAt = IndexWhere(
            statements, s => s is IfStatementSyntax { Condition: { } c } && c.ToString().Contains("HasPermissionAsync"));
        var controllerAt = IndexWhere(statements, s => Declares(s, "__c"));

        Assert.Equal(shape.Authorized, uidAt >= 0);
        Assert.Equal(shape.Authorized, unauthorizedAt >= 0);
        Assert.Equal(shape.HookBlocks, hooks);
        var hookAt = Enumerable.Range(0, statements.Count)
            .Where(i => i != permissionAt && i < controllerAt && ReadsAHookId(statements[i])).ToList();
        Assert.Equal(shape.HookBlocks > 0, hookAt.Count > 0);
        Assert.Equal(shape.Permission, permissionAt >= 0);
        Assert.True(controllerAt >= 0, "the controller construction statement was not found");
        Assert.True(stageAt < controllerAt, "the stage must precede the controller construction");

        if (!shape.Authorized)
        {
            Assert.Equal(0, stageAt);
            return;
        }

        Assert.True(stageAt > unauthorizedAt, "the stage must follow the authentication refusal");
        Assert.All(hookAt, hook => Assert.True(stageAt > hook, "the stage must follow every tenant hook statement"));
        if (shape.Permission) Assert.True(stageAt < permissionAt, "the stage must precede the permission gate");
    }
}
