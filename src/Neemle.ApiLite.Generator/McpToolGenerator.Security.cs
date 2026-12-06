using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

// The security of an MCP tool: what the wrapper refuses, in the order REST refuses it. Authentication first (a call
// whose caller is no user), then the tenancy admission the wrapper already runs, then the admission stage every tool
// passes, then the permission. The rule that says which tool needs which is ActionSecurity, shared with REST.
public sealed partial class McpToolGenerator
{
    // The REST wording (ApiHelpers.UnauthorizedText and ForbiddenText); a test holds the two sides equal.
    internal const string UnauthorizedText = "Unauthorized";
    internal const string ForbiddenText = "Forbidden";

    private const string AuthorizerType = "Neemle.ApiLite.IAuthorizer";
    private const string DenialAuditType = "Neemle.ApiLite.IPermissionDenialAudit";
    private const string DenialRecordType = "Neemle.ApiLite.PermissionDenialAudit";
    private const string RefusalType = "Neemle.ApiLite.AdmissionRefusal";
    private const string PermissionType = "Neemle.ApiLite.McpPermission";

    // A tenant argument of the tool: its text (what the tenancy admission is given) and the slot that holds its value.
    private sealed record TenantUse(string Argument, CsExpression Text, string Local, string Helper, bool Optional);

    private sealed record SecurityInputs(
        SourceProductionContext Spc, Compilation Compilation, string Where, ActionSecurity.Security Security,
        IReadOnlyDictionary<string, (string Expr, string Helper, bool Optional)> Slots,
        IReadOnlyList<TenantUse> Tenants);

    private sealed record DenialRow(string EntityType, string Attempted, CsExpression EntityId);

    private sealed record Gates(CsStatement[] Authentication, CsStatement[] Admission, CsStatement[] Permission);

    private Gates? SecurityGates(SecurityInputs input)
    {
        DenialRow? row = null;
        if (!input.Security.DenialAudits.IsDefaultOrEmpty && !TryDenialRow(input, out row)) return null;
        var permission = input.Security.Permission is { } required
            ? PermissionChecks(required, row, input.Tenants).ToArray()
            : [];
        // A compilation that does not reference the runtime has no admission stage to call: nothing to emit there.
        var admission = input.Compilation.GetTypeByMetadataName(RefusalType) is null ? [] : Admission();
        return new Gates(Authentication(input.Security), admission, permission);
    }

    private CsExpression Refusal(string text) =>
        ToolError(Cs.Literal(text), Envelope(ErrorKind("Forbidden"), Cs.Literal(text)));

    // A call whose caller is no user (McpCaller.UserId missing or not a Guid reaches the wrapper as Guid.Empty).
    private CsStatement[] Authentication(ActionSecurity.Security security) =>
        security.Authorize
            ? [Guard(Cs.Binary(CsOperator.Equal, Cs.Id("__uid"), Gen.TypeRef("System.Guid").Member("Empty")),
                Cs.Return(Refusal(UnauthorizedText)))]
            : [];

    // Every tool passes the admission stage, as every REST endpoint does. A host that registers no stage is open.
    private CsStatement[] Admission()
    {
        var stage = Cs.Id("__stage");
        var resolve = Gen.Generic(Gen.TypeRef(Resolver).Member("GetService"), Gen.TypeOf(B.AdmissionStage))
            .Call(Cs.Id(Scope));
        var refused = Cs.Binary(
            CsOperator.AndAlso,
            Gen.IsNot(stage, Cs.ConstantPattern(Cs.Literal(null))),
            Gen.Not(Cs.Await(stage.Member("AdmitAsync").Call(Cs.Id("__http")))));
        return
        [
            Cs.Var("__http", Gen.TypeRef(RefusalType).Member("ContextOf").Call(Cs.Id(Scope))),
            Cs.Var("__stage", resolve),
            Guard(refused, Cs.Return(
                Gen.TypeRef(RefusalType).Member("McpAnswer").Call(Cs.Id("__http"), Cs.Id("__id")))),
        ];
    }

    // One question per declared tenant argument (all must pass); none declared asks about no tenant.
    private IEnumerable<CsStatement> PermissionChecks(
        string permission, DenialRow? row, IReadOnlyList<TenantUse> tenants)
    {
        yield return Cs.Var("__authorizer", Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
            Gen.TypeOf(AuthorizerType)).Call(Cs.Id(Scope)));
        if (tenants.Count == 0)
        {
            yield return PermissionCheck(permission, Cs.Literal(null), null, null);
            yield break;
        }
        for (var i = 0; i < tenants.Count; i++)
        {
            var local = $"__tenant{i}";
            var parsed = Gen.TypeRef(PermissionType).Member("TryTenantOf").Call(tenants[i].Text, Gen.OutVar(local));
            yield return Guard(Gen.Not(parsed), Cs.Return(Refusal(ForbiddenText)));
            yield return PermissionCheck(permission, Cs.Id(local), row, tenants[i]);
        }
    }

    private CsStatement PermissionCheck(string permission, CsExpression tenant, DenialRow? row, TenantUse? use)
    {
        var denied = new List<CsStatement>();
        if (row is not null && use is not null)
            denied.Add(Cs.Statement(Cs.Await(Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
                Gen.TypeOf(DenialAuditType)).Call(Cs.Id(Scope)).Member("RecordAsync").Call(
                Gen.New(Gen.TypeOf(DenialRecordType), Cs.Id("__uid"), Cs.Id(use.Local), Cs.Literal(null),
                    Cs.Literal(row.EntityType), row.EntityId, Cs.Literal(row.Attempted))))));
        denied.Add(Cs.Return(Refusal(ForbiddenText)));
        var allowed = Cs.Await(Cs.Id("__authorizer").Member("HasPermissionAsync")
            .Call(Cs.Id("__uid").Member("ToString").Call(), Cs.Literal(permission), tenant));
        return Guard(Gen.Not(allowed), denied.ToArray());
    }

    // The denial row REST files, for an MCP tool: the tenant and the entity id come from tool arguments, and a
    // declaration that has no such argument cannot be filed and is reported instead of dropped.
    private bool TryDenialRow(SecurityInputs input, out DenialRow? row)
    {
        row = null;
        var audits = input.Security.DenialAudits;
        var declaration = audits[0];
        var reason = audits.Length != 1 ? "exactly one [AuditPermissionDenial] declaration is allowed"
            : input.Security.Permission is null ? "the declaration requires [RequirePermission]"
            : string.IsNullOrWhiteSpace(declaration.EntityType) || string.IsNullOrWhiteSpace(declaration.Attempted)
                ? "entityType and attempted must be non-blank compile-time strings"
            : TenantReason(input.Tenants);
        CsExpression entityId = Gen.TypeRef("System.Guid").Member("Empty");
        if (reason is null && declaration.EntityIdRouteParameter is { } name)
        {
            if (input.Slots.TryGetValue(name, out var slot) && slot.Helper == "GidN" && !slot.Optional)
                entityId = Cs.Id(slot.Expr);
            else
                reason = $"EntityIdRouteParameter '{name}' must name a required Guid parameter the tool binds "
                    + $"(this tool binds {List(input.Slots.Keys)})";
        }
        if (reason is not null)
        {
            input.Spc.ReportDiagnostic(Diagnostic.Create(InvalidMcpDenialAudit, null, input.Where, reason));
            return false;
        }
        row = new DenialRow(declaration.EntityType!, declaration.Attempted!, entityId);
        return true;
    }

    private static string? TenantReason(IReadOnlyList<TenantUse> tenants) =>
        tenants.Count == 0
            ? "the declaration needs a tenant to file the row against, and the tool declares no TenantArg"
            : tenants.FirstOrDefault(x => x.Helper != "GidN" || x.Optional) is { } loose
                ? $"TenantArg '{loose.Argument}' must be a required Guid argument: a denial row names a tenant id"
                : null;

    private static readonly DiagnosticDescriptor InvalidMcpDenialAudit = new(
        "APILITE034", "An [AuditPermissionDenial] on an [McpTool] cannot be filed as the REST endpoint files it",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);
}
