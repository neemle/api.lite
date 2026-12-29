using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

public sealed partial class McpToolGenerator
{
    private sealed record RootAsk(DeclaredUse Use, ImmutableArray<ModelDeclaration> Chain, CsExpression Value)
    {
        public ModelDeclaration Root => Chain[Chain.Length - 1];
    }

    private IEnumerable<CsStatement> DeclaredPermissionChecks(
        string permission, GateQuestions.Denial? row, SecurityInputs input, DeclaredPlan plan)
    {
        var asks = RootAsks(input, plan);
        foreach (var ask in asks.Where(a => ModelHooks.IsGuid(a.Root.IdType)))
            yield return Guard(
                Cs.Binary(CsOperator.Equal, ask.Value, Gen.TypeRef("System.Guid").Member("Empty")),
                EmptyRootRefusal(input, ask));
        var plain = PlainAsk(plan, asks, input);
        for (var n = 0; n < asks.Count; n++)
            yield return RootCheck(permission, row, input, asks, n);
        if (plain is not null) yield return plain(permission);
    }

    // An empty id a ParentOf or a Resolve answered: the library refuses it with no permission asked, so it is handed to
    // the declared denial audit like the refusals McpHost decides. A root that is the caller's own argument was refused
    // as invalid where it was read: its guard is never taken, and no audit call is written into it.
    private CsStatement[] EmptyRootRefusal(SecurityInputs input, RootAsk ask)
    {
        var refused = new List<CsStatement>();
        var answered = ask.Use.Resolved || ask.Root.Token != ask.Use.Model.Token;
        if (answered && input.Declarations.Audit is { } audit)
            refused.Add(Cs.Statement(Cs.Await(RefusalRecord(
                audit, Cs.Id(Scope), Cs.Id("__uid"), Cs.Literal(RefusedTool), Cs.Literal(input.Tool)))));
        refused.Add(Cs.Return(Refusal(ForbiddenText)));
        return [.. refused];
    }

    private static List<RootAsk> RootAsks(SecurityInputs input, DeclaredPlan plan) =>
        [.. plan.Uses.Select(use =>
        {
            var chain = ChainOf(input.Declarations, use.Model);
            var value = chain.Length == 1 ? Present(use) : Cs.Id(ParentLocal(use, chain.Length - 1));
            return new RootAsk(use, chain, value);
        })];

    private System.Func<string, CsStatement>? PlainAsk(
        DeclaredPlan plan, IReadOnlyList<RootAsk> asks, SecurityInputs input)
    {
        if (plan.Uses.Any(u => u.Resolved || !u.Optional)) return null;
        var absent = asks.Select(a => (CsExpression)Cs.Binary(CsOperator.Equal, a.Value, Cs.Literal(null)))
            .Aggregate<CsExpression, CsExpression?>(null, (all, next) =>
                all is null ? next : Cs.Binary(CsOperator.AndAlso, all, next));
        return permission =>
        {
            CsStatement[] asked =
            [
                .. AuthorizerStatements(),
                GateQuestions.AuthorizerPermission(WrapperCaller, permission, Forbidding()),
            ];
            return absent is null ? Cs.Block(asked) : Guard(absent, asked);
        };
    }

    private CsStatement RootCheck(
        string permission, GateQuestions.Denial? row, SecurityInputs input, IReadOnlyList<RootAsk> asks, int index)
    {
        var ask = asks[index];
        var granted = $"__granted{index}";
        var hook = new ModelHookPlan(ask.Chain, null, null, null, input.Declarations.Audit);
        var source = Source(ask.Chain, ask.Use);
        var steps = ask.Root.Methods.Permission is null ? AuthorizerStatements() : [];
        return Guard(
            FirstOfRoot(asks, index),
            [.. steps, Cs.Var(granted, GateQuestions.PermissionQuestion(hook, permission, source)),
                Guard(Gen.Not(Cs.Id(granted)), GateQuestions.Denied(hook, row, source, Forbidding()))]);
    }

    private static CsExpression FirstOfRoot(IReadOnlyList<RootAsk> asks, int index)
    {
        var ask = asks[index];
        CsExpression condition = Gen.IsNot(ask.Value, Cs.ConstantPattern(Cs.Literal(null)));
        for (var earlier = 0; earlier < index; earlier++)
            if (asks[earlier].Root.Token == ask.Root.Token)
                condition = Cs.Binary(
                    CsOperator.AndAlso, condition,
                    Cs.Binary(CsOperator.NotEqual, ask.Value, asks[earlier].Value));
        return condition;
    }

    private static CsExpression ServiceOf(string service) => ServiceFrom(service, Cs.Id(Scope));

    private static CsExpression ServiceFrom(string service, CsExpression services) =>
        Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"), Gen.TypeOf(ModelHooks.Plain(service)))
            .Call(services);
}
