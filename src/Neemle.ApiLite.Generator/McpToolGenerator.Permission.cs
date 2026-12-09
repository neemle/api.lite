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
                Cs.Return(Refusal(ForbiddenText)));
        var plain = PlainAsk(plan, asks, input);
        for (var n = 0; n < asks.Count; n++)
            yield return RootCheck(permission, row, input, asks, n);
        if (plain is not null) yield return plain(permission);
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
            var granted = Gen.Not(Cs.Await(PlainQuestion(permission, Cs.Literal(null))));
            CsStatement[] asked = [.. AuthorizerStatements(input), Guard(granted, Cs.Return(Refusal(ForbiddenText)))];
            return absent is null ? Cs.Block(asked) : Guard(absent, asked);
        };
    }

    private static CsExpression PlainQuestion(string permission, CsExpression root) =>
        Cs.Id("__authorizer").Member("HasPermissionAsync").Call(Cs.Id("__user"), Cs.Literal(permission), root);

    private CsStatement RootCheck(
        string permission, DenialRow? row, SecurityInputs input, IReadOnlyList<RootAsk> asks, int index)
    {
        var ask = asks[index];
        var granted = $"__granted{index}";
        var denied = new List<CsStatement>();
        if (row is not null) denied.Add(Cs.Statement(Cs.Await(DeniedRow(input, row, ask))));
        denied.Add(Cs.Return(Refusal(ForbiddenText)));
        var steps = ask.Root.Methods.Permission is null ? AuthorizerStatements(input) : [];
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
        return PlainQuestion(permission, ModelHooks.IsGuid(root.IdType) ? ask.Value : Cs.Literal(null));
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
            _ => ChainId(ask.Use, chain, p.Model!),
        }).ToArray();
        return ServiceOf(audit.Service).Member(audit.Method).Call(arguments);
    }

    private static CsExpression ChainId(DeclaredUse use, ImmutableArray<ModelDeclaration> chain, string token)
    {
        var step = chain.ToList().FindIndex(m => m.Token == token);
        if (step < 0) return CsEmit.Default();
        var local = step == 0 ? Present(use) : Cs.Id(ParentLocal(use, step));
        return Plain(ModelHooks.Kind(chain[step].IdType), local);
    }
}
