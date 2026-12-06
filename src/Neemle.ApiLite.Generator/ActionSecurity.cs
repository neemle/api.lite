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

    // Authorize: the caller must be authenticated. Permission: the [RequirePermission] argument, null when none.
    internal sealed record Security(
        bool Authorize, string? Permission, ImmutableArray<ApiGenerator.PermissionDenialAuditDeclaration> DenialAudits);

    // Authentication is required by a class [Authorize], a method [Authorize], a [RequirePermission] or a [CurrentUser]
    // parameter. [CurrentPat] does not require it: the predicate is the one REST has always applied.
    internal static Security Of(IMethodSymbol method)
    {
        var permission = ApiGenerator.AttrArg(method, PermissionAttribute);
        var authorize = ApiGenerator.HasAttr(method.ContainingType, AuthorizeAttribute)
            || ApiGenerator.HasAttr(method, AuthorizeAttribute)
            || permission is not null
            || method.Parameters.Any(p => ApiGenerator.HasAttr(p, CurrentUserAttribute));
        return new Security(authorize, permission, DenialAudits(method));
    }

    private static ImmutableArray<ApiGenerator.PermissionDenialAuditDeclaration> DenialAudits(IMethodSymbol method) =>
        method.GetAttributes()
            .Where(x => x.AttributeClass?.ToDisplayString() == DenialAuditAttribute)
            .Select(x => new ApiGenerator.PermissionDenialAuditDeclaration(
                x.ConstructorArguments.Length > 0 ? x.ConstructorArguments[0].Value as string : null,
                x.ConstructorArguments.Length > 1 ? x.ConstructorArguments[1].Value as string : null,
                x.NamedArguments.FirstOrDefault(n => n.Key == "EntityIdRouteParameter").Value.Value as string))
            .ToImmutableArray();
}
