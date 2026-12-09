using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

// The security of an MCP tool: what the wrapper refuses, in the order REST refuses it. Authentication first of all (a
// call whose caller is no user learns nothing from argument errors), then the tenancy admission the wrapper already
// runs, the tenant and scope access gates, the admission stage every tool passes, and the permission. The rule that
// says which tool needs which is ActionSecurity, shared with REST.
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
    private sealed record TenantUse(string Argument, CsExpression Text, string Helper, bool Optional);

    // Where a refusal of the tool is reported: the generation context, the route text and the method's location.
    private sealed record Reporter(SourceProductionContext Spc, string Where, Location? Site)
    {
        public void Report(DiagnosticDescriptor descriptor, string detail) =>
            Spc.ReportDiagnostic(Diagnostic.Create(descriptor, Site, Where, detail));
    }

    // The tool's bound arguments the security rule reads: the slots by name, the tenant and the scope arguments.
    private sealed record ToolArguments(
        IReadOnlyDictionary<string, (string Expr, string Helper, bool Optional)> Slots,
        IReadOnlyList<TenantUse> Tenants, IReadOnlyList<TenantUse> Scopes);

    internal sealed record RoleGates(
        bool Owner, bool Member, string? OwnerOrPermission, bool ScopeMutate, bool Default)
    {
        internal bool TenantRole => Owner || Member || OwnerOrPermission is not null;

        internal bool AsksTenant => TenantRole || Default;

        internal bool AsksScope => ScopeMutate || Default;

        internal static RoleGates Of(ActionSecurity.Security security) =>
            new(
                LegacyDeclarations.Owner(security.Gates), LegacyDeclarations.Member(security.Gates),
                LegacyDeclarations.OwnerOrPermission(security.Gates), LegacyDeclarations.ScopeMutate(security.Gates),
                security.Authorize && !security.SkipResourceGates);
    }

    private sealed record SecurityInputs(
        Reporter Reporter, Compilation Compilation, ActionSecurity.Security Security, ToolArguments Arguments,
        string Caller, ModelDeclarations Declarations, DeclaredPlan? Declared)
    {
        internal RoleGates Roles => RoleGates.Of(Security);
    }

    private sealed record DenialRow(string EntityType, string Attempted, CsExpression EntityId);

    private sealed record Gates(
        CsStatement[] Authentication, CsStatement[] Access, CsStatement[] Admission, CsStatement[] Permission);

    private Gates? SecurityGates(SecurityInputs input)
    {
        DenialRow? row = null;
        if (RolesConflict(input)) return null;
        if (!input.Security.DenialAudits.IsDefaultOrEmpty && !TryDenialRow(input, out row)) return null;
        if (AccessOf(input) is not { } access || PermissionRejected(input)) return null;
        var permission = input.Security.Permission is { } required
            ? PermissionChecks(required, row, input).ToArray()
            : [];
        // The stage is an ASP.NET service run with the request's HttpContext. A compilation that references neither the
        // runtime nor ASP.NET and dependency injection (not a web host: nothing can serve it through MapApiLite) has
        // no stage to call, and nothing is emitted there.
        var admission = AdmitsRequests(input.Compilation) ? Admission(input) : [];
        return new Gates(Authentication(input.Security), access, admission, permission);
    }

    private static bool RolesConflict(SecurityInputs input)
    {
        if (input.Security.Gates.Count <= 1) return false;
        input.Reporter.Report(ApiGenerator.BothTenantPredicateAttributes, "MCP");
        return true;
    }

    private CsStatement[]? AccessOf(SecurityInputs input) =>
        input.Declared is { } plan ? DeclaredAccess(input, plan) : AccessGates(input);

    private bool PermissionRejected(SecurityInputs input) =>
        input.Declared is { } plan ? DeclaredPermissionRejected(input, plan) : ScopePermissionRejected(input);

    // A permission on a tool with a scope is asked about the scope's tenant: the scope must be a required Guid.
    private bool ScopePermissionRejected(SecurityInputs input)
    {
        if (input.Security.Permission is null || input.Arguments.Scopes.Count == 0) return false;
        if (GuidArgReason(input.Arguments.Scopes, "ScopeArg") is not { } reason) return false;
        Reject(input, "a permission on a scope-bound tool is asked about the scope's tenant: " + reason);
        return true;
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

    // What REST asks of ITenantAccess in its tenant and scope hook, in the same position (after the tenancy admission):
    // for every tenant and scope argument the tool declares, the question a role attribute names, else CanAccessTenant
    // and CanAccessScope. An id that is not a Guid, or is empty, is refused here, before anything is asked. The tenant
    // of each scope is read here too (REST reads it in the same hook), for the permission to be asked about.
    private CsStatement[]? AccessGates(SecurityInputs input)
    {
        if (!input.Security.Authorize) return [];
        if (AccessRejection(input) is { } reason) return Reject(input, reason);
        var steps = new AccessSteps([], [], []);
        TenantSteps(input, steps);
        ScopeSteps(input, steps);
        CsStatement[] service = steps.Asks ? [AccessService()] : [];
        return [.. steps.Parses, .. service, .. steps.Checks, .. steps.Reads];
    }

    // The statements of the access gate by kind. Every id is read first, so a call with a bad id later in the list is
    // refused before the first question is asked; the questions then follow in the order of the declarations.
    private sealed record AccessSteps(List<CsStatement> Parses, List<CsStatement> Checks, List<CsStatement> Reads)
    {
        internal bool Asks => Checks.Count + Reads.Count > 0;
    }

    // Why a role attribute cannot be asked of the tool, or null: it names an argument the tool does not declare as a
    // required Guid.
    private static string? AccessRejection(SecurityInputs input)
    {
        var s = input.Roles;
        if (s.TenantRole && GuidArgReason(input.Arguments.Tenants, "TenantArg") is { } tenant)
            return "a tenant-role gate asks ITenantAccess about a tenant: " + tenant;
        if (s.ScopeMutate && GuidArgReason(input.Arguments.Scopes, "ScopeArg") is { } scope)
            return "[RequireScopeMutate] asks ITenantAccess about a scope: " + scope;
        return null;
    }

    private CsStatement AccessService() =>
        Cs.Var("__access", Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
            Gen.TypeOf(B.TenantAccess)).Call(Cs.Id(Scope)));

    // Every tenant argument is read when a question or the permission will be asked about it, and asked about when the
    // tool is private (the role attribute's question, else CanAccessTenant).
    private void TenantSteps(SecurityInputs input, AccessSteps steps)
    {
        var s = input.Roles;
        var asked = s.AsksTenant;
        if (!asked && input.Security.Permission is null) return;
        for (var i = 0; i < input.Arguments.Tenants.Count; i++)
        {
            steps.Parses.Add(Parsed(input.Arguments.Tenants[i], $"__tenant{i}"));
            if (asked) steps.Checks.Add(TenantCheck(s, i));
        }
    }

    // The same for the scope arguments; the tenant each scope belongs to is read too when the scope is asked about
    // (REST reads it in the same hook, for the request's facts) or a permission is asked about it.
    private void ScopeSteps(SecurityInputs input, AccessSteps steps)
    {
        var s = input.Roles;
        var asked = s.AsksScope;
        if (!asked && input.Security.Permission is null) return;
        for (var i = 0; i < input.Arguments.Scopes.Count; i++)
        {
            steps.Parses.Add(Parsed(input.Arguments.Scopes[i], $"__scopeId{i}"));
            if (asked) steps.Checks.Add(ScopeCheck(s, i));
            steps.Reads.Add(ScopeTenantRead(i));
        }
    }

    // The text of an id argument as a Guid?: null when none was given; text that is no id, or the empty id, is
    // refused.
    private CsStatement Parsed(TenantUse use, string local) =>
        Guard(Gen.Not(Gen.TypeRef(PermissionType).Member("TryTenantOf").Call(use.Text, Gen.OutVar(local))),
            Cs.Return(Refusal(ForbiddenText)));

    private CsStatement TenantCheck(RoleGates s, int index)
    {
        var tenant = Cs.Id($"__tenant{index}");
        var access = Cs.Id("__access");
        var denied = s.TenantRole
            ? TenantDenied(s, access, tenant.Member("Value"))
            : Gen.Not(Cs.Await(access.Member("CanAccessTenant").Call(Cs.Id("__uid"), tenant.Member("Value"))));
        return Guard(Cs.Binary(CsOperator.AndAlso, tenant.Member("HasValue"), denied),
            Cs.Return(Refusal(ForbiddenText)));
    }

    private CsStatement ScopeCheck(RoleGates s, int index)
    {
        var scope = Cs.Id($"__scopeId{index}");
        var check = s.ScopeMutate ? "CanMutateScope" : "CanAccessScope";
        var denied = Gen.Not(Cs.Await(Cs.Id("__access").Member(check).Call(Cs.Id("__uid"), scope.Member("Value"))));
        return Guard(Cs.Binary(CsOperator.AndAlso, scope.Member("HasValue"), denied),
            Cs.Return(Refusal(ForbiddenText)));
    }

    // The tenant a scope belongs to, read where REST reads it (once the scope is accessible); none for a scope argument
    // that was not given.
    private static CsStatement ScopeTenantRead(int index)
    {
        var scope = Cs.Id($"__scopeId{index}");
        var read = Cs.Await(Cs.Id("__access").Member("ScopeTenantId").Call(scope.Member("Value")));
        return Cs.Var($"__scopeTenant{index}", Gen.Conditional(scope.Member("HasValue"), read, Cs.Literal(null)));
    }

    private CsStatement[]? Reject(SecurityInputs input, string reason)
    {
        input.Reporter.Report(InvalidMcpRoleGate, reason);
        return null;
    }

    // The condition under which the tenant gate refuses: owner, else member, else owner-or-permission.
    private CsExpression TenantDenied(RoleGates s, CsExpression access, CsExpression tenant)
    {
        var uid = Cs.Id("__uid");
        var owner = Cs.Binary(CsOperator.NotEqual, Cs.Await(access.Member("TenantOwner").Call(tenant)), uid);
        if (s.Owner) return owner;
        if (s.Member) return Gen.Not(Cs.Await(access.Member("IsTenantMember").Call(uid, tenant)));
        var holds = Cs.Await(access.Member("HasPermission").Call(uid, tenant, Cs.Literal(s.OwnerOrPermission!)));
        return Cs.Binary(CsOperator.AndAlso, owner, Gen.Not(holds));
    }

    private IEnumerable<CsStatement> PermissionChecks(string permission, DenialRow? row, SecurityInputs input) =>
        input.Declared is { } plan
            ? DeclaredPermissionChecks(permission, row, input, plan)
            : LegacyPermissionChecks(permission, row, input);

    private IEnumerable<CsStatement> LegacyPermissionChecks(string permission, DenialRow? row, SecurityInputs input)
    {
        foreach (var statement in AuthorizerStatements(input)) yield return statement;
        var candidates = Enumerable.Range(0, input.Arguments.Scopes.Count)
            .Select(i => (CsExpression)Cs.Id($"__scopeTenant{i}"))
            .Concat(Enumerable.Range(0, input.Arguments.Tenants.Count).Select(i => Cs.Id($"__tenant{i}")))
            .ToArray();
        var ask = Gen.TypeRef(PermissionType).Member("AskAsync").Call(Cs.Id("__authorizer"), Cs.Id("__user"),
            Cs.Literal(permission), Gen.ArrayOf(Cs.Nullable(Cs.Type("global::System.Guid")), candidates));
        yield return Cs.Var("__asked", Cs.Await(ask));
        var denied = new List<CsStatement>();
        if (row is not null) denied.Add(DenialRecord(row));
        denied.Add(Cs.Return(Refusal(ForbiddenText)));
        yield return Guard(Gen.Not(Cs.Id("__asked").Member("Allowed")), denied.ToArray());
    }

    private CsStatement[] AuthorizerStatements(SecurityInputs input)
    {
        var canonical = Cs.Id("__uid").Member("ToString").Call();
        return
        [
            Cs.Var("__authorizer", Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
                Gen.TypeOf(AuthorizerType)).Call(Cs.Id(Scope))),
            Cs.Var("__user", input.Caller == McpCallerType
                ? Cs.Binary(CsOperator.Coalesce, Cs.Id("__pat").Member("UserId"), canonical)
                : canonical),
        ];
    }

    // The row of a permission that was asked and refused, for the tenant it was refused for. A call refused unasked (a
    // scope whose tenant is the empty id) has no such tenant and files no row: nobody was denied a permission.
    private CsStatement DenialRecord(DenialRow row)
    {
        var asked = Cs.Id("__asked").Member("Tenant");
        var record = Cs.Statement(Cs.Await(Gen.Generic(Gen.TypeRef(Resolver).Member("GetRequiredService"),
            Gen.TypeOf(DenialAuditType)).Call(Cs.Id(Scope)).Member("RecordAsync").Call(
            Gen.New(Gen.TypeOf(DenialRecordType), Cs.Id("__uid"), asked.Member("Value"),
                Cs.Literal(null), Cs.Literal(row.EntityType), row.EntityId, Cs.Literal(row.Attempted)))));
        return Guard(Gen.IsNot(asked, Cs.ConstantPattern(Cs.Literal(null))), record);
    }

    // The denial row REST files, for an MCP tool: the tenant and the entity id come from tool arguments, and a
    // declaration that has no such argument cannot be filed and is reported instead of dropped.
    private bool TryDenialRow(SecurityInputs input, out DenialRow? row)
    {
        row = null;
        var declaration = input.Security.DenialAudits[0];
        var reason = DenialDeclarationReason(input, declaration);
        CsExpression entityId = Gen.TypeRef("System.Guid").Member("Empty");
        if (reason is null && declaration.EntityIdRouteParameter is { } name)
            reason = DenialEntityId(input, name, ref entityId);
        if (reason is not null)
        {
            input.Reporter.Report(InvalidMcpDenialAudit, reason);
            return false;
        }
        row = new DenialRow(declaration.EntityType!, declaration.Attempted!, entityId);
        return true;
    }

    // Why the declaration itself cannot be filed, or null.
    private static string? DenialDeclarationReason(
        SecurityInputs input, ApiGenerator.PermissionDenialAuditDeclaration declaration) =>
        input.Security.DenialAudits.Length != 1 ? "exactly one [AuditPermissionDenial] declaration is allowed"
            : input.Security.Permission is null ? "the declaration requires [RequirePermission]"
            : string.IsNullOrWhiteSpace(declaration.EntityType) || string.IsNullOrWhiteSpace(declaration.Attempted)
                ? "entityType and attempted must be non-blank compile-time strings"
            : input.Declared is { } plan ? DeclaredRowReason(input, plan)
            : TenantReason(input.Arguments.Tenants);

    // The entity id the row carries, taken from the named required Guid argument; else the reason it cannot be.
    private static string? DenialEntityId(SecurityInputs input, string name, ref CsExpression entityId)
    {
        if (input.Arguments.Slots.TryGetValue(name, out var slot) && slot.Helper == "GidN" && !slot.Optional)
        {
            entityId = Cs.Id(slot.Expr);
            return null;
        }
        return $"EntityIdRouteParameter '{name}' must name a required Guid parameter the tool binds "
            + $"(this tool binds {List(input.Arguments.Slots.Keys)})";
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

    internal static readonly DiagnosticDescriptor InvalidMcpRoleGate = new(
        "APILITE035", "A model gate on an [McpTool] cannot be asked as the REST endpoint asks it",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor InvalidMcpDenialAudit = new(
        "APILITE034", "An [AuditPermissionDenial] on an [McpTool] cannot be filed as the REST endpoint files it",
        "{0}: {1}",
        "ApiLite", DiagnosticSeverity.Error, true);
}
