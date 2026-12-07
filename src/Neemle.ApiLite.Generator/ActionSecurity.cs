using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// What an action requires of its caller, decided in ONE place. The REST endpoint generator and the MCP tool generator
// both ask here, so an action that is both a REST endpoint and an [McpTool] cannot be public on one surface and private
// on the other. There is no [AllowAnonymous] and no policy name in this library, so there is nothing else to read.
internal static class ActionSecurity
{
    internal const string AuthorizeAttribute = "Neemle.ApiLite.AuthorizeAttribute";
    internal const string PermissionAttribute = "Neemle.ApiLite.RequirePermissionAttribute";
    internal const string DenialAuditAttribute = "Neemle.ApiLite.AuditPermissionDenialAttribute";
    internal const string CurrentUserAttribute = "Neemle.ApiLite.CurrentUserAttribute";
    internal const string TenantOwnerAttribute = "Neemle.ApiLite.RequireTenantOwnerAttribute";
    internal const string TenantMemberAttribute = "Neemle.ApiLite.RequireTenantMemberAttribute";
    internal const string OwnerOrPermissionAttribute = "Neemle.ApiLite.RequireTenantOwnerOrPermissionAttribute";
    internal const string ScopeMutateAttribute = "Neemle.ApiLite.RequireScopeMutateAttribute";

    // Authorize: the caller must be authenticated. Permission: the [RequirePermission] argument, null when none. The
    // tenant-role gates ([RequireTenantOwner], [RequireTenantMember], [RequireTenantOwnerOrPermission(key)],
    // [RequireScopeMutate]) are asked of ITenantAccess after authentication, on both surfaces.
    internal sealed record Security(
        bool Authorize, string? Permission, ImmutableArray<ApiGenerator.PermissionDenialAuditDeclaration> DenialAudits,
        bool TenantOwner = false, bool TenantMember = false, string? OwnerOrPermission = null, bool ScopeMutate = false,
        bool SkipTenantResolution = false)
    {
        internal bool TenantRole => TenantOwner || TenantMember || OwnerOrPermission is not null;

        // More than one is APILITE021 on both surfaces: the one predicate the hook substitutes is never a composition.
        internal int TenantPredicates =>
            ActionSecurity.TenantPredicates(TenantOwner, TenantMember, OwnerOrPermission is not null);

        // REST asks ITenantAccess.CanAccessTenant / CanAccessScope of every authenticated action whose route carries
        // the tenant or scope, unless the controller skips tenant resolution; a role attribute replaces the question.
        internal bool DefaultAccess => Authorize && !SkipTenantResolution;

        // The tenant and the scope questions the action is asked of ITenantAccess (the role attribute's, else the
        // default one). Where REST asks them its hook stamps the ids on the request's facts; MCP does the same.
        internal bool AsksTenant => TenantRole || DefaultAccess;

        internal bool AsksScope => ScopeMutate || DefaultAccess;
    }

    // How many of the three tenant-predicate attributes an action carries.
    internal static int TenantPredicates(bool owner, bool member, bool ownerOrPermission) =>
        (owner ? 1 : 0) + (member ? 1 : 0) + (ownerOrPermission ? 1 : 0);

    // Authentication is required by a class [Authorize], a method [Authorize], a [RequirePermission] or a [CurrentUser]
    // parameter. [CurrentPat] does not require it: the predicate is the one REST has always applied.
    internal static Security Of(IMethodSymbol method)
    {
        // An attribute whose argument is not a string (null) still marks the action: an empty permission is asked, and
        // an authorizer refuses it, rather than the declaration silently becoming no gate.
        var permission = Required(method, PermissionAttribute);
        var authorize = ApiGenerator.HasAttr(method.ContainingType, AuthorizeAttribute)
            || ApiGenerator.HasAttr(method, AuthorizeAttribute)
            || permission is not null
            || method.Parameters.Any(p => ApiGenerator.HasAttr(p, CurrentUserAttribute));
        return new Security(authorize, permission, DenialAudits(method),
            ApiGenerator.HasAttr(method, TenantOwnerAttribute), ApiGenerator.HasAttr(method, TenantMemberAttribute),
            Required(method, OwnerOrPermissionAttribute),
            ApiGenerator.HasAttr(method, ScopeMutateAttribute),
            ApiGenerator.HasSkipTenantResolution(method.ContainingType));
    }

    private static string? Required(IMethodSymbol method, string attribute) =>
        ApiGenerator.HasAttr(method, attribute) ? ApiGenerator.AttrArg(method, attribute) ?? "" : null;

    private static ImmutableArray<ApiGenerator.PermissionDenialAuditDeclaration> DenialAudits(IMethodSymbol method) =>
        method.GetAttributes()
            .Where(x => x.AttributeClass?.ToDisplayString() == DenialAuditAttribute)
            .Select(x => new ApiGenerator.PermissionDenialAuditDeclaration(
                x.ConstructorArguments.Length > 0 ? x.ConstructorArguments[0].Value as string : null,
                x.ConstructorArguments.Length > 1 ? x.ConstructorArguments[1].Value as string : null,
                x.NamedArguments.FirstOrDefault(n => n.Key == "EntityIdRouteParameter").Value.Value as string))
            .ToImmutableArray();
}
