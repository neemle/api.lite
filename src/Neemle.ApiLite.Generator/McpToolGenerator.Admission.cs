using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

public sealed partial class McpToolGenerator
{
    private sealed record FactsCandidate(CsExpression Present, CsStatement[] Stamps);

    private CsStatement[] Admission(SecurityInputs input)
    {
        var stage = Cs.Id("__stage");
        var resolve = Gen.Generic(Gen.TypeRef(Resolver).Member("GetService"), Gen.TypeOf(B.AdmissionStage))
            .Call(Cs.Id(Scope));
        var inside = new List<CsStatement>
        {
            Cs.Var("__http", Gen.TypeRef(RefusalType).Member("ContextOf").Call(Cs.Id(Scope))),
        };
        inside.AddRange(Admit(FactsCandidates(input), FactsLocal(input)));
        return [Cs.Var("__stage", resolve), Guard(Gen.IsNot(stage, Cs.ConstantPattern(Cs.Literal(null))), [.. inside])];
    }

    private CsStatement? FactsLocal(SecurityInputs input)
    {
        var type = input.Declared is null ? B.RequestFacts : input.Declarations.Facts?.Type;
        if (type is null) return null;
        var plain = input.Declared is null ? type : ModelHooks.Plain(type);
        return Cs.Var("__facts", Gen.TypeRef(plain).Member("Of").Call(Cs.Id("__http")));
    }

    private static List<FactsCandidate> FactsCandidates(SecurityInputs input)
    {
        if (!input.Security.Authorize) return [];
        return input.Declared is { } plan ? DeclaredCandidates(input, plan) : LegacyCandidates(input);
    }

    private static List<FactsCandidate> DeclaredCandidates(SecurityInputs input, DeclaredPlan plan) =>
        [.. plan.Uses.Select(use => new FactsCandidate(
            Gen.IsNot(Present(use), Cs.ConstantPattern(Cs.Literal(null))), DeclaredStamps(input, use)))];

    private static CsStatement[] DeclaredStamps(SecurityInputs input, DeclaredUse use)
    {
        if (input.Declarations.Facts is null) return [];
        var chain = ChainOf(input.Declarations, use.Model);
        return [.. input.Declarations.Models.Select(model => Cs.Statement(Cs.Assign(
            Cs.Id("__facts").Member(DeclaredTypes.Pascal(model.Token)), FactOf(use, chain, model))))];
    }

    private static CsExpression FactOf(
        DeclaredUse use, ImmutableArray<ModelDeclaration> chain, ModelDeclaration model)
    {
        var step = chain.ToList().FindIndex(m => m.Token == model.Token);
        return step switch
        {
            < 0 => Cs.Literal(null),
            0 => Present(use),
            _ => Cs.Id(ParentLocal(use, step)),
        };
    }

    private static List<FactsCandidate> LegacyCandidates(SecurityInputs input)
    {
        var candidates = new List<FactsCandidate>();
        for (var i = 0; input.Roles.AsksTenant && i < input.Arguments.Tenants.Count; i++)
        {
            var tenant = Cs.Id($"__tenant{i}");
            candidates.Add(new FactsCandidate(tenant.Member("HasValue"), Stamp(tenant, null)));
        }

        for (var i = 0; input.Roles.AsksScope && i < input.Arguments.Scopes.Count; i++)
        {
            var scope = Cs.Id($"__scopeId{i}");
            candidates.Add(new FactsCandidate(scope.Member("HasValue"), Stamp(Cs.Id($"__scopeTenant{i}"), scope)));
        }

        return candidates;
    }

    private CsStatement[] Admit(IReadOnlyList<FactsCandidate> candidates, CsStatement? facts)
    {
        var admit = Guard(
            Gen.Not(Cs.Await(Cs.Id("__stage").Member("AdmitAsync").Call(Cs.Id("__http")))),
            Cs.Return(Gen.TypeRef(RefusalType).Member("McpAnswer").Call(Cs.Id("__http"), Cs.Id("__id"))));
        if (candidates.Count == 0) return [admit];
        CsStatement[] head = facts is null ? [] : [facts];
        if (candidates.Count == 1) return [.. head, .. candidates[0].Stamps, admit];
        var statements = new List<CsStatement>(head) { Cs.Var("__stamped", Cs.Literal(false)) };
        foreach (var candidate in candidates)
            statements.Add(Guard(
                candidate.Present, [.. candidate.Stamps, Gen.Assign("__stamped", Cs.Literal(true)), admit]));
        statements.Add(Guard(Gen.Not(Cs.Id("__stamped")), admit));
        return [.. statements];
    }

    private static CsStatement[] Stamp(CsExpression tenant, CsExpression? scope) =>
    [
        Cs.Statement(Cs.Assign(Cs.Id("__facts").Member("TenantId"), tenant)),
        Cs.Statement(Cs.Assign(Cs.Id("__facts").Member("ScopeId"), scope ?? Cs.Literal(null))),
    ];
}
