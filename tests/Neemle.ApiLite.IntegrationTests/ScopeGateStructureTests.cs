using Neemle.ApiLite.Generator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public class ScopeGateStructureTests
{
    private const string HarnessSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace GateStructureHarness;

        [ApiController("scopes/{scopeId}/things")]
        public class HarnessController
        {
            [Post("")]
            [RequireScopeMutate]
            public Task<IResult> Create([CurrentUser] Guid userId, Guid scopeId) =>
                Task.FromResult(Results.Text("created:" + scopeId, "text/plain"));

            [Get("list")]
            public Task<IResult> List([CurrentUser] Guid userId, Guid scopeId) =>
                Task.FromResult(Results.Text("listed:" + scopeId, "text/plain"));
        }
        """;

    private const string MutatePredicate = "CanMutateScope";
    private const string AccessPredicate = "CanAccessScope";

    private const string ArmCensusSource = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;

        namespace GateArmCensus;

        [ApiController("scopes/{scopeId}/arms")]
        public class ArmController
        {
            [Get("plain")]
            public Task<IResult> Plain([CurrentUser] Guid userId, Guid scopeId) =>
                Task.FromResult(Results.Text("x", "text/plain"));

            [Post("mutate")]
            [RequireScopeMutate]
            public Task<IResult> Mutate([CurrentUser] Guid userId, Guid scopeId) =>
                Task.FromResult(Results.Text("x", "text/plain"));
        }

        [ApiController("tenants/{tenantId}/members")]
        public class TenantArmController
        {
            [Get("member")]
            [RequireTenantMember]
            public Task<IResult> Member([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("x", "text/plain"));

            [Get("owner")]
            [RequireTenantOwner]
            public Task<IResult> Owner([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("x", "text/plain"));

            [Get("owner-or-permission")]
            [RequireTenantOwnerOrPermission("arm.read")]
            public Task<IResult> OwnerOrPermission([CurrentUser] Guid userId, Guid tenantId) =>
                Task.FromResult(Results.Text("x", "text/plain"));
        }
        """;

    private static readonly Lazy<string> ArmCensus = new(() =>
    {
        var built = EndpointRuntimeHarness.Build(
            "GateArmCensus", ArmCensusSource, declarations: TenantDeclarations.Owning);
        EndpointRuntimeHarness.AssertNoErrors("generator", built.GeneratorDiagnostics);
        Assert.False(string.IsNullOrWhiteSpace(built.Source), "the endpoint generator emitted nothing");
        return built.Source;
    });

    private static string[] EmittedArmPredicates(string? emittedSource = null)
    {
        var emitted = emittedSource ?? ArmCensus.Value;
        var names = System.Text.RegularExpressions.Regex
            .Matches(emitted, @"__scopeIdAccess\.(Can[A-Za-z0-9_]*)\s*\(")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();

        Assert.True(names.Length > 0,
            "the emitted endpoint text carries no __scopeIdAccess.Can* authorization arm at all, so the arm set "
            + "derived here is empty and every assertion over it would be vacuously true");
        return names;
    }

    [Fact(DisplayName = "the generated scope gate runs UNCONDITIONALLY on every path into its endpoint, on BOTH arms of the emitted conditional")]
    public void The_generated_gate_is_unconditional_on_both_emitted_arms()
    {
        var gates = GateSites();
        var armsExercised = gates.Select(g => g.Predicate).Distinct().OrderBy(s => s, StringComparer.Ordinal);
        var armsInTemplate = EmittedArmPredicates();

        Assert.True(armsInTemplate.SequenceEqual(armsExercised, StringComparer.Ordinal),
            "the harness did not exercise every authorization arm the emitted text carries. The emitted arms are ["
            + string.Join(", ", armsInTemplate) + "] and this run emitted [" + string.Join(", ", armsExercised)
            + "]. If an arm was added, add an action to HarnessSource that selects it; do not relax this assertion.");

        var conditional = gates.Where(g => g.Failure is not null).ToList();

        Assert.True(conditional.Count == 0,
            "a generated scope gate is NOT unconditional on every path into its endpoint:\n"
            + string.Join("\n", conditional.Select(g => "  " + g.Predicate + ": " + g.Failure))
            + "\nThis run examined " + gates.Count + " emitted gate instance(s).");
    }

    [Fact(DisplayName = "the emitted gate is EXACTLY ONE predicate — the emitted conditional SUBSTITUTES a tier, it never composes two")]
    public void The_emitted_gate_is_exactly_one_predicate_per_endpoint()
    {
        var gates = GateSites();
        var composed = gates.Where(g => g.PredicateCount != 1).ToList();

        Assert.True(composed.Count == 0,
            "an emitted scope gate does not test exactly one authorization predicate: "
            + string.Join("; ", composed.Select(g => g.Predicate + " — "
                + (g.PredicateCount < 0
                    ? "its condition COMPOSES with a logical operator"
                    : "its condition holds " + g.PredicateCount + " tenant-access invocation(s)")
                + ": " + g.Condition)));

        Assert.Equal(
            EmittedArmPredicates(),
            gates.Select(g => g.Predicate).Distinct().OrderBy(s => s, StringComparer.Ordinal).ToArray());
    }

    [Fact(DisplayName = "the RequestFacts stamps sit OUTSIDE the predicate choice, so selecting a tier cannot drop one")]
    public void The_shared_stamps_are_siblings_of_the_gate_and_not_inside_either_arm()
    {
        var gates = GateSites();
        var orphaned = new List<string>();

        foreach (var g in gates)
        {
            var siblings = g.EnclosingBlock.Statements.Where(s => s != g.Test).ToList();
            var inside = g.Test.DescendantNodes().OfType<InvocationExpressionSyntax>()
                .Any(i => i.ToString().Contains("ScopeTenantId", StringComparison.Ordinal));
            var stamps = siblings.Count(s => s.ToString().Contains("RequestFacts", StringComparison.Ordinal));
            var lookup = siblings.Count(s => s.ToString().Contains("ScopeTenantId", StringComparison.Ordinal));

            if (inside) orphaned.Add(g.Predicate + ": the ScopeTenantId lookup is INSIDE the gate's if");
            if (stamps < 2) orphaned.Add(g.Predicate + ": only " + stamps
                + " RequestFacts stamp(s) are siblings of the gate rather than 2");
            if (lookup < 1) orphaned.Add(g.Predicate + ": the ScopeTenantId lookup is not a sibling of the gate");
        }

        Assert.True(orphaned.Count == 0,
            "a RequestFacts stamp has moved inside the predicate choice: " + string.Join("; ", orphaned));
    }

    [Fact(DisplayName = "the emitted endpoint text carries both scope predicates, so the population examined here exists")]
    public void The_emitted_endpoints_carry_both_scope_predicates()
    {
        var endpoints = ArmCensus.Value;

        Assert.True(endpoints.Contains(MutatePredicate, StringComparison.Ordinal)
                 && endpoints.Contains(AccessPredicate, StringComparison.Ordinal),
            "the emitted endpoint text no longer carries both scope predicates, so the population this "
            + "file examines has moved and every other test here is examining nothing");
    }

    private const string MutatedDenyBranch = """
        public class M
        {
            public void Run()
            {
                var __app = Route.MapPost("/x", async (HttpContext ctx) =>
                {
                    if (!await __scopeIdAccess.CanMutateScope(__uid, __scopeId))
                    {
                        if (bypass) { await InvokeHandler(ctx); return; }
                        await global::Neemle.ApiLite.ApiHelpers.Forbidden().ExecuteAsync(ctx);
                        return;
                    }
                    await Handle(ctx);
                });
            }
        }
        """;

    private const string HonestDenyBranch = """
        public class M
        {
            public void Run()
            {
                var __app = Route.MapPost("/x", async (HttpContext ctx) =>
                {
                    if (!await __scopeIdAccess.CanMutateScope(__uid, __scopeId))
                    {
                        await global::Neemle.ApiLite.ApiHelpers.Forbidden().ExecuteAsync(ctx);
                        return;
                    }
                    await Handle(ctx);
                });
            }
        }
        """;

    [Fact(DisplayName = "a deny branch that terminates AND contains a Forbidden is still REJECTED when an inner branch bypasses it")]
    public void The_deny_branch_rule_rejects_an_inner_bypass()
    {
        var mutated = GateSites(CSharpSyntaxTree.ParseText(MutatedDenyBranch)).Single();
        var honest = GateSites(CSharpSyntaxTree.ParseText(HonestDenyBranch)).Single();

        Assert.True(honest.Failure is null,
            "the CONTROL failed, so the mutant proves nothing: the rule rejects the honest shape too. Control failure: "
            + honest.Failure);

        Assert.True(mutated.Failure is not null,
            "the deny-branch rule ACCEPTED a branch containing an inner bypass above the refusal");

        Assert.True(mutated.Failure!.Contains("BRANCHES INTERNALLY", StringComparison.Ordinal),
            "the mutant was rejected, but not on the deny branch BRANCHING. Reported instead: " + mutated.Failure);
    }

    [Fact(DisplayName = "the authorization arm set is READ FROM the emitted text, so a third arm cannot be added and stay invisible")]
    public void The_arm_set_is_derived_from_the_emitted_text_and_not_pinned_here()
    {
        var real = EmittedArmPredicates();
        var withAThirdArm = EmittedArmPredicates(
            "if (!await __scopeIdAccess.CanMutateScope(u, p)) { }\n"
            + "else if (!await __scopeIdAccess.CanAdministerScope(u, p)) { }\n"
            + "else if (!await __scopeIdAccess.CanAccessScope(u, p)) { }\n");

        Assert.True(real.SequenceEqual(new[] { AccessPredicate, MutatePredicate }, StringComparer.Ordinal),
            "the arm set derived from the real emitted endpoint text is now [" + string.Join(", ", real)
            + "] rather than the two arms this file was written against");

        Assert.True(
            withAThirdArm.SequenceEqual(
                new[] { AccessPredicate, "CanAdministerScope", MutatePredicate }, StringComparer.Ordinal),
            "EmittedArmPredicates did not pick up a third authorization arm from synthetic text that contains one. It returned ["
            + string.Join(", ", withAThirdArm) + "]");

        Assert.True(!real.SequenceEqual(withAThirdArm, StringComparer.Ordinal),
            "EmittedArmPredicates returned the same set for text with a THIRD arm as for the real one, so it is not reading the text");
    }

    private sealed record GateSite(
        string Predicate, int PredicateCount, string Condition,
        IfStatementSyntax Test, BlockSyntax EnclosingBlock, string? Failure);

    private static List<GateSite> GateSites(SyntaxTree? source = null)
    {
        var tree = source ?? EmittedTree();
        var root = tree.GetRoot();
        var sites = new List<GateSite>();

        foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (inv.Expression is not MemberAccessExpressionSyntax ma) continue;
            var predicate = ma.Name.Identifier.Text;
            if (predicate is not (MutatePredicate or AccessPredicate)) continue;
            if (ma.Expression is not IdentifierNameSyntax recv || recv.Identifier.Text != "__scopeIdAccess") continue;

            var body = EndpointBody(inv);
            var test = inv.FirstAncestorOrSelf<StatementSyntax>() as IfStatementSyntax;
            if (body is null || test is null || !test.Condition.Contains(inv))
            {
                sites.Add(new GateSite(predicate, 0, inv.ToString(),
                    SyntaxFactory.IfStatement(SyntaxFactory.ParseExpression("true"), SyntaxFactory.Block()),
                    SyntaxFactory.Block(),
                    "the gate is not consumed by an `if` inside an endpoint delegate body, so nothing "
                    + "here can establish that its verdict is ever tested"));
                continue;
            }

            var count = test.Condition.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
                .Count(i => i.Expression is MemberAccessExpressionSyntax m
                         && m.Expression is IdentifierNameSyntax r && r.Identifier.Text == "__scopeIdAccess");
            var composed = test.Condition.DescendantNodesAndSelf().OfType<BinaryExpressionSyntax>()
                .Any(b => b.IsKind(SyntaxKind.LogicalAndExpression)
                       || b.IsKind(SyntaxKind.LogicalOrExpression)
                       || b.IsKind(SyntaxKind.CoalesceExpression));
            sites.Add(new GateSite(predicate, composed ? -1 : count, test.Condition.ToString(), test,
                (BlockSyntax)test.Parent!, Classify(inv, test, body)));
        }

        Assert.True(sites.Count > 0,
            "no scope gate was found in the emitted endpoint source at all. This assertion exists so "
            + "that a generator change which stops emitting the hook fails LOUDLY here instead of "
            + "turning every clause below vacuously true.");
        return sites;
    }

    private static string? Classify(InvocationExpressionSyntax inv, IfStatementSyntax test, BlockSyntax body)
    {
        if (body.DescendantNodes().OfType<GotoStatementSyntax>().Any())
            return "(d) the endpoint delegate contains a `goto`, so lexical order is not control order "
                 + "and no other clause can be reasoned about";

        for (var n = test.Parent; n != body; n = n?.Parent)
        {
            if (n is null) return "(a) the gate's verdict test is not lexically inside the endpoint delegate body";
            if (n is not BlockSyntax)
                return "(a) the gate sits inside a " + n.Kind() + ", so there is a path into this "
                     + "endpoint on which the gate does not run at all";
        }

        var cond = test.Condition;
        if (cond is not PrefixUnaryExpressionSyntax not || !not.IsKind(SyntaxKind.LogicalNotExpression)
            || Unwrap(not.Operand) != inv)
            return "(b) the condition is not the negation of the gate call alone: " + cond;

        foreach (var s in Preceding(test, body))
        {
            if (s is LocalDeclarationStatementSyntax) continue;
            if (s is IfStatementSyntax g && g.Else is null && Terminates(g.Statement)) continue;
            if (Terminates(s)) continue;
            return "(c) a statement above the gate neither declares a local nor terminates the "
                 + "delegate, so the handler is reachable without the gate's verdict: " + Flat(s);
        }

        if (!Terminates(test.Statement))
            return "(e) the deny branch FALLS THROUGH to the handler — it does not terminate the "
                 + "delegate. The gate runs, the verdict is computed, and the endpoint proceeds anyway: "
                 + Flat(test.Statement);

        var branch = test.Statement.DescendantNodes().FirstOrDefault(IsBranching);
        if (branch is not null)
            return "(e) the deny branch BRANCHES INTERNALLY (a " + branch.Kind() + "), so there is a "
                 + "path through it that does not reach the refusal. Terminating somewhere is not "
                 + "refusing everywhere: an inner `if (bypass) { await InvokeHandler(); return; }` "
                 + "placed above the refusal both terminates the delegate and leaves a Forbidden in "
                 + "the block, which is why this is a STRUCTURAL test and not a search of the block's "
                 + "text: " + Flat(test.Statement);

        var refuses = test.Statement.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>()
            .Any(i => i.Expression is MemberAccessExpressionSyntax m
                   && m.Name.Identifier.Text == "Forbidden");
        if (!refuses)
            return "(e) the deny branch terminates but does not refuse — no Forbidden(...) is INVOKED "
                 + "on it. Resolved from the emitted syntax tree, never from a substring of the "
                 + "block's text, so the word appearing in a comment, a string or an unreachable "
                 + "statement does not satisfy it: " + Flat(test.Statement);

        return null;
    }

    private static bool IsBranching(SyntaxNode n) => n switch
    {
        IfStatementSyntax or SwitchStatementSyntax or SwitchExpressionSyntax
            or ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax
            or DoStatementSyntax or TryStatementSyntax or GotoStatementSyntax
            or ConditionalExpressionSyntax or ConditionalAccessExpressionSyntax
            or ParenthesizedLambdaExpressionSyntax or SimpleLambdaExpressionSyntax
            or LocalFunctionStatementSyntax => true,
        BinaryExpressionSyntax b => b.IsKind(SyntaxKind.LogicalAndExpression)
                                 || b.IsKind(SyntaxKind.LogicalOrExpression)
                                 || b.IsKind(SyntaxKind.CoalesceExpression),
        _ => false,
    };

    private static IEnumerable<StatementSyntax> Preceding(StatementSyntax stmt, BlockSyntax body)
    {
        var cursor = stmt;
        while (true)
        {
            if (cursor.Parent is not BlockSyntax block) yield break;
            foreach (var s in block.Statements)
            {
                if (s == cursor) break;
                yield return s;
            }
            if (block == body) yield break;
            if (block.Parent is not StatementSyntax parent) yield break;
            cursor = parent;
        }
    }

    private static bool Terminates(StatementSyntax? s) => s switch
    {
        null => false,
        ReturnStatementSyntax => true,
        ThrowStatementSyntax => true,
        BlockSyntax b => b.Statements.Count > 0 && Terminates(b.Statements[^1]),
        IfStatementSyntax i => i.Else is not null && Terminates(i.Statement) && Terminates(i.Else.Statement),
        _ => false,
    };

    private static ExpressionSyntax Unwrap(ExpressionSyntax e) => e switch
    {
        ParenthesizedExpressionSyntax p => Unwrap(p.Expression),
        AwaitExpressionSyntax a => Unwrap(a.Expression),
        _ => e,
    };

    private static BlockSyntax? EndpointBody(SyntaxNode gate)
    {
        for (var n = gate.Parent; n is not null; n = n.Parent)
            if (n is ParenthesizedLambdaExpressionSyntax l && l.Block is not null) return l.Block;
        return null;
    }

    private static string Flat(SyntaxNode n)
    {
        var text = System.Text.RegularExpressions.Regex.Replace(n.ToString(), @"\s+", " ").Trim();
        return text.Length <= 160 ? text : text[..159] + "…";
    }

    private static readonly Lazy<SyntaxTree> Emitted = new(() =>
    {
        var built = EndpointRuntimeHarness.Build(
            "GateStructureHarness", HarnessSource, declarations: TenantDeclarations.Owning);
        var errors = built.GeneratorDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0,
            "the generator reported errors, so the emitted tree examined here is not a real build's: "
            + string.Join(" | ", errors.Select(e => e.ToString())));
        Assert.False(string.IsNullOrWhiteSpace(built.Source), "no ApiLite.Endpoints.g.cs was emitted");
        return CSharpSyntaxTree.ParseText(built.Source);
    });

    private static SyntaxTree EmittedTree() => Emitted.Value;
}
