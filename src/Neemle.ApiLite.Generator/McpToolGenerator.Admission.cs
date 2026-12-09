using System.Collections.Generic;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

// The admission stage of an MCP tool call, and what it is told about the request. REST stamps the tenant and the scope
// of the route on the request's facts (RequestFacts) in its hooks, before the stage runs, so a stage that refuses a
// tenant or a scope sees which one. The wrapper stamps the same facts at the same position: after the tenancy admission
// and the access questions, before the stage.
public sealed partial class McpToolGenerator
{
    // One tenant or scope the stage is asked about: whether it was given, the tenant and the scope the facts then hold
    // (no scope: null). A scope's tenant is the one ITenantAccess.ScopeTenantId answered, none when it answered none.
    private sealed record FactsCandidate(CsExpression Present, CsExpression Tenant, CsExpression? Scope);

    // Every tool passes the admission stage, as every REST endpoint does. A host that registers no stage is open, and
    // then no HTTP context is looked up at all.
    private CsStatement[] Admission(SecurityInputs input)
    {
        var stage = Cs.Id("__stage");
        var resolve = Gen.Generic(Gen.TypeRef(Resolver).Member("GetService"), Gen.TypeOf(B.AdmissionStage))
            .Call(Cs.Id(Scope));
        var inside = new List<CsStatement>
        {
            Cs.Var("__http", Gen.TypeRef(RefusalType).Member("ContextOf").Call(Cs.Id(Scope))),
        };
        inside.AddRange(Admit(FactsCandidates(input)));
        return [Cs.Var("__stage", resolve), Guard(Gen.IsNot(stage, Cs.ConstantPattern(Cs.Literal(null))), [.. inside])];
    }

    // The tenants and the scopes the tool is asked about, in the order of the questions. A public tool is asked none
    // (REST runs no tenant or scope hook for it), nor is a controller that skips tenant resolution.
    private static List<FactsCandidate> FactsCandidates(SecurityInputs input)
    {
        var security = input.Security;
        var candidates = new List<FactsCandidate>();
        if (!security.Authorize) return candidates;
        for (var i = 0; input.Roles.AsksTenant && i < input.Arguments.Tenants.Count; i++)
        {
            var tenant = Cs.Id($"__tenant{i}");
            candidates.Add(new FactsCandidate(tenant.Member("HasValue"), tenant, null));
        }
        for (var i = 0; input.Roles.AsksScope && i < input.Arguments.Scopes.Count; i++)
        {
            var scope = Cs.Id($"__scopeId{i}");
            candidates.Add(new FactsCandidate(scope.Member("HasValue"), Cs.Id($"__scopeTenant{i}"), scope));
        }
        return candidates;
    }

    // The stage is asked once for a tool that names nothing, and once for the one tenant or scope it names (as REST
    // asks it of a route). REST has one tenant or one scope per route and an MCP tool may name several: the stage is
    // asked once for each one that was given, with the facts of that one, and one refusal refuses the call (fail
    // closed: no tenant is ever left unseen by the stage). When none was given it is asked once with no facts.
    private CsStatement[] Admit(IReadOnlyList<FactsCandidate> candidates)
    {
        var admit = Guard(
            Gen.Not(Cs.Await(Cs.Id("__stage").Member("AdmitAsync").Call(Cs.Id("__http")))),
            Cs.Return(Gen.TypeRef(RefusalType).Member("McpAnswer").Call(Cs.Id("__http"), Cs.Id("__id"))));
        if (candidates.Count == 0) return [admit];
        var facts = Cs.Var("__facts", Gen.TypeRef(B.RequestFacts).Member("Of").Call(Cs.Id("__http")));
        if (candidates.Count == 1) return [facts, .. Stamp(candidates[0]), admit];
        var statements = new List<CsStatement> { facts, Cs.Var("__stamped", Cs.Literal(false)) };
        foreach (var candidate in candidates)
            statements.Add(Guard(
                candidate.Present, [.. Stamp(candidate), Gen.Assign("__stamped", Cs.Literal(true)), admit]));
        statements.Add(Guard(Gen.Not(Cs.Id("__stamped")), admit));
        return [.. statements];
    }

    // The facts the stage reads: both are set for every candidate, so one candidate's scope never stays on the next.
    private static CsStatement[] Stamp(FactsCandidate candidate) =>
    [
        Cs.Statement(Cs.Assign(Cs.Id("__facts").Member("TenantId"), candidate.Tenant)),
        Cs.Statement(Cs.Assign(Cs.Id("__facts").Member("ScopeId"), candidate.Scope ?? Cs.Literal(null))),
    ];
}
