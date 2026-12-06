using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

// The security of an MCP tool: what the wrapper refuses, in the order REST refuses it. Authentication first of all (a
// call whose caller is no user learns nothing from argument errors), then the tenancy admission the wrapper already
// runs, the tenant-role gates, the admission stage every tool passes, and the permission. The rule that says which
// tool needs which is ActionSecurity, shared with REST.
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
    private const string McpCallerType = "Neemle.ApiLite.McpCaller";
    private const string HttpContextType = "Microsoft.AspNetCore.Http.HttpContext";

    // A tenant argument of the tool: its text (what the tenancy admission is given) and the slot that holds its value.
    private sealed record TenantUse(string Argument, CsExpression Text, string Local, string Helper, bool Optional);

    private sealed record SecurityInputs(
        SourceProductionContext Spc, Compilation Compilation, string Where, ActionSecurity.Security Security,
        IReadOnlyDictionary<string, (string Expr, string Helper, bool Optional)> Slots,
        IReadOnlyList<TenantUse> Tenants, IReadOnlyList<TenantUse> Scopes, string Caller);

    private sealed record DenialRow(string EntityType, string Attempted, CsExpression EntityId);

    private sealed record Gates(
        CsStatement[] Authentication, CsStatement[] Roles, CsStatement[] Admission, CsStatement[] Permission);

    private Gates? SecurityGates(SecurityInputs input)
    {
        DenialRow? row = null;
        if (!input.Security.DenialAudits.IsDefaultOrEmpty && !TryDenialRow(input, out row)) return null;
        if (RoleGates(input) is not { } roles) return null;
        if (input.Security.Permission is not null && input.Scopes.Count > 0
            && GuidArgReason(input.Scopes, "ScopeArg") is { } scopeReason)
        {
            Reject(input, "a permission on a scope-bound tool is asked about the scope's tenant: " + scopeReason);
            return null;
        }
        var permission = input.Security.Permission is { } required
            ? PermissionChecks(required, row, input).ToArray()
            : [];
        // The stage is an ASP.NET service run with the request's HttpContext. A compilation that references neither the
        // runtime nor ASP.NET and dependency injection (not a web host: nothing can serve it through MapApiLite) has
        // no stage to call, and nothing is emitted there.
        var admission = AdmitsRequests(input.Compilation) ? Admission() : [];
        return new Gates(Authentication(input.Security), roles, admission, permission);
    }

    private static bool AdmitsRequests(Compilation compilation) =>
        new[] { RefusalType, HttpContextType, Resolver }.All(t => compilation.GetTypeByMetadataName(t) is not null);

    private CsExpression Refusal(string text) =>
        ToolError(Cs.Literal(text), Envelope(ErrorKind("Forbidden"), Cs.Literal(text)));

    // A call whose caller is no user (McpCaller.UserId missing or not a Guid reaches the wrapper as Guid.Empty).
    private CsStatement[] Authentication(ActionSecurity.Security security) =>
        security.Authorize
            ? [Guard(Cs.Binary(CsOperator.Equal, Cs.Id("__uid"), Gen.TypeRef("System.Guid").Member("Empty")),
                Cs.Return(Refusal(UnauthorizedText)))]
            : [];

    // Every tool passes the admission stage, as every REST endpoint does. A host that registers no stage is open, and
    // then no HTTP context is looked up at all.
    private CsStatement[] Admission()
    {
        var stage = Cs.Id("__stage");
        var http = Cs.Id("__http");
        var resolve = Gen.Generic(Gen.TypeRef(Resolver).Member("GetService"), Gen.TypeOf(B.AdmissionStage))
            .Call(Cs.Id(Scope));
        var refused = Guard(
            Gen.Not(Cs.Await(stage.Member("AdmitAsync").Call(http))),
            Cs.Return(Gen.TypeRef(RefusalType).Member("McpAnswer").Call(http, Cs.Id("__id"))));
        return
        [
            Cs.Var("__stage", resolve),
            Guard(
                Gen.IsNot(stage, Cs.ConstantPattern(Cs.Literal(null))),
                Cs.Var("__http", Gen.TypeRef(RefusalType).Member("ContextOf").Call(Cs.Id(Scope))),
                refused),
        ];
    }

    // The tenant-role gates REST asks of ITenantAccess, in the same position (after the tenancy admission): refused
    // unless the caller is the tenant's owner, a member, the owner or holder of a permission, or may mutate the scope.
    private CsStatement[]? RoleGates(SecurityInputs input)
    {
        var s = input.Security;
        if (!s.Authorize || !(s.TenantRole || s.ScopeMutate)) return [];
        if (s.TenantRole && GuidArgReason(input.Tenants, "TenantArg") is { } tenantReason)
            return Reject(input, "a tenant-role gate asks ITenantAccess about a tenant: " + tenantReason);
        if (s.ScopeMutate && GuidArgReason(input.Scopes, "ScopeArg") is { } scopeReason)
            return Reject(input, "[RequireScopeMutate] asks ITenantAccess about a scope: " + scopeReason);
        var access = Cs.Id("__access");
        var statements = new List<CsStatement>
        {
            Cs.Var("__access", Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
                Gen.TypeOf(B.TenantAccess)).Call(Cs.Id(Scope))),
        };
        if (s.TenantRole)
            statements.AddRange(input.Tenants.Select(t => Guard(TenantDenied(s, access, Cs.Id(t.Local)),
                Cs.Return(Refusal(ForbiddenText)))));
        if (s.ScopeMutate)
            statements.AddRange(input.Scopes.Select(x => Guard(
                Gen.Not(Cs.Await(access.Member("CanMutateScope").Call(Cs.Id("__uid"), Cs.Id(x.Local)))),
                Cs.Return(Refusal(ForbiddenText)))));
        return statements.ToArray();
    }

    private CsStatement[]? Reject(SecurityInputs input, string reason)
    {
        input.Spc.ReportDiagnostic(Diagnostic.Create(InvalidMcpRoleGate, null, input.Where, reason));
        return null;
    }

    // The condition under which the tenant gate refuses: owner, else member, else owner-or-permission.
    private CsExpression TenantDenied(ActionSecurity.Security s, CsExpression access, CsExpression tenant)
    {
        var uid = Cs.Id("__uid");
        var owner = Cs.Binary(CsOperator.NotEqual, Cs.Await(access.Member("TenantOwner").Call(tenant)), uid);
        if (s.TenantOwner) return owner;
        if (s.TenantMember) return Gen.Not(Cs.Await(access.Member("IsTenantMember").Call(uid, tenant)));
        var holds = Cs.Await(access.Member("HasPermission").Call(uid, tenant, Cs.Literal(s.OwnerOrPermission!)));
        return Cs.Binary(CsOperator.AndAlso, owner, Gen.Not(holds));
    }

    // One question per declared tenant argument (all must pass); none declared asks about no tenant.
    private IEnumerable<CsStatement> PermissionChecks(string permission, DenialRow? row, SecurityInputs input)
    {
        var tenants = input.Tenants;
        yield return Cs.Var("__authorizer", Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
            Gen.TypeOf(AuthorizerType)).Call(Cs.Id(Scope)));
        // The user as the authenticator spelt it, as REST hands it over; the Guid's own spelling when the host does not
        // carry the caller as an McpCaller.
        var canonical = Cs.Id("__uid").Member("ToString").Call();
        yield return Cs.Var("__user", input.Caller == McpCallerType
            ? Cs.Binary(CsOperator.Coalesce, Cs.Id("__pat").Member("UserId"), canonical)
            : canonical);
        // As REST: a scope that belongs to a tenant makes that tenant the one the permission is asked about, over a
        // tenant argument.
        var scope = input.Scopes.Count > 0 ? Cs.Id("__scopeTenant") : null;
        if (scope is not null)
        {
            yield return Cs.Var("__tenantAccess", Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
                Gen.TypeOf(B.TenantAccess)).Call(Cs.Id(Scope)));
            yield return Cs.Var("__scopeTenant", Cs.Await(
                Cs.Id("__tenantAccess").Member("ScopeTenantId").Call(Cs.Id(input.Scopes[0].Local))));
        }
        if (tenants.Count == 0)
        {
            yield return PermissionCheck(permission, scope ?? Cs.Literal(null), null, null);
            yield break;
        }
        for (var i = 0; i < tenants.Count; i++)
        {
            var local = $"__tenant{i}";
            var parsed = Gen.TypeRef(PermissionType).Member("TryTenantOf").Call(tenants[i].Text, Gen.OutVar(local));
            yield return Guard(Gen.Not(parsed), Cs.Return(Refusal(ForbiddenText)));
            var asked = scope is null ? Cs.Id(local) : Cs.Binary(CsOperator.Coalesce, scope, Cs.Id(local));
            yield return PermissionCheck(permission, asked, row, tenants[i], scope);
        }
    }

    private CsStatement PermissionCheck(
        string permission, CsExpression tenant, DenialRow? row, TenantUse? use, CsExpression? scope = null)
    {
        var denied = new List<CsStatement>();
        if (row is not null && use is not null)
            denied.Add(Cs.Statement(Cs.Await(Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
                Gen.TypeOf(DenialAuditType)).Call(Cs.Id(Scope)).Member("RecordAsync").Call(
                Gen.New(Gen.TypeOf(DenialRecordType), Cs.Id("__uid"),
                    scope is null ? Cs.Id(use.Local) : Cs.Binary(CsOperator.Coalesce, scope, Cs.Id(use.Local)),
                    Cs.Literal(null),
                    Cs.Literal(row.EntityType), row.EntityId, Cs.Literal(row.Attempted))))));
        denied.Add(Cs.Return(Refusal(ForbiddenText)));
        var allowed = Cs.Await(Cs.Id("__authorizer").Member("HasPermissionAsync")
            .Call(Cs.Id("__user"), Cs.Literal(permission), tenant));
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

    private static string? GuidArgReason(IReadOnlyList<TenantUse> uses, string declaration) =>
        uses.Count == 0
            ? $"the tool declares no {declaration}, so the gate has no id to ask about"
            : uses.FirstOrDefault(x => x.Helper != "GidN" || x.Optional) is { } loose
                ? $"{declaration} '{loose.Argument}' must be a required Guid argument"
                : null;

    private static string? TenantReason(IReadOnlyList<TenantUse> tenants) =>
        tenants.Count == 0
            ? "the declaration needs a tenant to file the row against, and the tool declares no TenantArg"
            : tenants.FirstOrDefault(x => x.Helper != "GidN" || x.Optional) is { } loose
                ? $"TenantArg '{loose.Argument}' must be a required Guid argument: a denial row names a tenant id"
                : null;

    private static readonly DiagnosticDescriptor InvalidMcpRoleGate = new(
        "APILITE035", "A tenant-role gate on an [McpTool] cannot be asked as the REST endpoint asks it",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly DiagnosticDescriptor InvalidMcpDenialAudit = new(
        "APILITE034", "An [AuditPermissionDenial] on an [McpTool] cannot be filed as the REST endpoint files it",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);
}
