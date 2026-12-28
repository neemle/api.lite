using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

public sealed partial class McpToolGenerator
{
    private sealed record RootAsk(DeclaredUse Use, ModelDeclaration Root, CsExpression Value);

    private IEnumerable<CsStatement> DeclaredPermissionChecks(
        string permission, DenialRow? row, SecurityInputs input, DeclaredPlan plan)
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
            return new RootAsk(use, chain[chain.Length - 1], value);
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
            var granted = Gen.Not(Cs.Await(PlainQuestion(permission)));
            CsStatement[] asked = [.. AuthorizerStatements(), Guard(granted, Cs.Return(Refusal(ForbiddenText)))];
            return absent is null ? Cs.Block(asked) : Guard(absent, asked);
        };
    }

    private static CsExpression PlainQuestion(string permission) =>
        Cs.Id("__authorizer").Member("HasPermissionAsync").Call(Cs.Id("__user"), Cs.Literal(permission));

    private CsStatement RootCheck(
        string permission, DenialRow? row, SecurityInputs input, IReadOnlyList<RootAsk> asks, int index)
    {
        var ask = asks[index];
        var granted = $"__granted{index}";
        var denied = new List<CsStatement>();
        if (row is not null) denied.Add(Cs.Statement(Cs.Await(DeniedRow(input, row, ask))));
        denied.Add(Cs.Return(Refusal(ForbiddenText)));
        var steps = ask.Root.Methods.Permission is null ? AuthorizerStatements() : [];
        return Guard(
            FirstOfRoot(asks, index),
            [.. steps, Cs.Var(granted, Cs.Await(RootQuestion(permission, ask))),
                Guard(Gen.Not(Cs.Id(granted)), [.. denied])]);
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

    private CsExpression RootQuestion(string permission, RootAsk ask)
    {
        var root = ask.Root;
        if (root.Methods.Permission is { } method)
            return ServiceOf(root.Service).Member(method).Call(
                Cs.Id("__uid"), Plain(ModelHooks.Kind(root.IdType), ask.Value), Cs.Literal(permission));
        return PlainQuestion(permission);
    }

    private static CsExpression ServiceOf(string service) =>
        Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"), Gen.TypeOf(ModelHooks.Plain(service)))
            .Call(Cs.Id(Scope));

    private static CsExpression DeniedRow(SecurityInputs input, DenialRow row, RootAsk ask)
    {
        var audit = input.Declarations.Audit!;
        var chain = ChainOf(input.Declarations, ask.Use.Model);
        var arguments = audit.Parameters.Select(p => p.Kind switch
        {
            AuditParameterKind.Actor => Cs.Id("__uid"),
            AuditParameterKind.EntityType => Cs.Literal(row.EntityType),
            AuditParameterKind.EntityId => row.EntityId,
            AuditParameterKind.Attempted => Cs.Literal(row.Attempted),
            _ => ChainId(ask.Use, chain, p),
        }).ToArray();
        return ServiceOf(audit.Service).Member(audit.Method).Call(arguments);
    }

    private static CsExpression ChainId(
        DeclaredUse use, ImmutableArray<ModelDeclaration> chain, AuditParameter parameter)
    {
        var step = chain.ToList().FindIndex(m => m.Token == parameter.Model);
        if (step < 0) return CsEmit.Unnamed(parameter);
        var local = step == 0 ? Present(use) : Cs.Id(ParentLocal(use, step));
        return Plain(ModelHooks.Kind(chain[step].IdType), local);
    }
}
