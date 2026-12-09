using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class ActionSecurity
{
    internal const string AuthorizeAttribute = "Neemle.ApiLite.AuthorizeAttribute";
    internal const string PermissionAttribute = "Neemle.ApiLite.RequirePermissionAttribute";
    internal const string DenialAuditAttribute = "Neemle.ApiLite.AuditPermissionDenialAttribute";
    internal const string CurrentUserAttribute = "Neemle.ApiLite.CurrentUserAttribute";

    internal sealed partial record Security(
        bool Authorize, string? Permission, ImmutableArray<ApiGenerator.PermissionDenialAuditDeclaration> DenialAudits,
        EquatableArray<GateUse> Gates, bool SkipResourceGates, EquatableArray<string> ModelTokens);

    internal static Security Of(IMethodSymbol method) => Of(method, ModelDeclarations.Empty);

    internal static Security Of(IMethodSymbol method, ModelDeclarations declarations) =>
        Of(method, declarations, ImmutableHashSet<string>.Empty);

    internal static Security Of(
        IMethodSymbol method, ModelDeclarations declarations, ImmutableHashSet<string> routeTokens)
    {
        var permission = Required(method, PermissionAttribute);
        var authorize = ApiGenerator.HasAttr(method.ContainingType, AuthorizeAttribute)
            || ApiGenerator.HasAttr(method, AuthorizeAttribute)
            || permission is not null
            || method.Parameters.Any(p => ApiGenerator.HasAttr(p, CurrentUserAttribute));
        return new Security(
            authorize, permission, DenialAudits(method), GateUses(method, declarations),
            ApiGenerator.HasSkipResourceGates(method.ContainingType), TokensOf(declarations, routeTokens));
    }

    internal static ImmutableArray<string> TokensOf(
        ModelDeclarations declarations, ImmutableHashSet<string> routeTokens) =>
        [.. declarations.Models.Select(m => m.Token).Where(routeTokens.Contains)];

    private static ImmutableArray<GateUse> GateUses(IMethodSymbol method, ModelDeclarations declarations)
    {
        var uses = ImmutableArray.CreateBuilder<GateUse>();
        foreach (var gate in declarations.Gates)
        foreach (var attribute in method.GetAttributes().Where(a => a.MetadataClassName() == gate.Attribute))
            uses.Add(new GateUse(
                gate.Attribute, gate.Model, gate.TakesArgument ? ArgumentOf(attribute) : null,
                HasParent(declarations, gate)));
        return uses.ToImmutable();
    }

    private static bool HasParent(ModelDeclarations declarations, GateDeclaration gate)
    {
        var answers = declarations.Models.Where(m => m.Token == gate.Model).Select(m => m.Parent is not null)
            .Distinct().ToArray();
        return answers.Length == 1 ? answers[0] : LegacyDeclarations.GatesChildModel(gate.Attribute);
    }

    private static string ArgumentOf(AttributeData attribute) =>
        attribute.ConstructorArguments is { Length: > 0 } arguments ? arguments[0].Value as string ?? "" : "";

    private static string? Required(IMethodSymbol method, string attribute) =>
        ApiGenerator.HasAttr(method, attribute) ? ApiGenerator.AttrArg(method, attribute) ?? "" : null;

    private static ImmutableArray<ApiGenerator.PermissionDenialAuditDeclaration> DenialAudits(IMethodSymbol method) =>
        method.GetAttributes()
            .Where(x => x.ClassName() == DenialAuditAttribute)
            .Select(x => new ApiGenerator.PermissionDenialAuditDeclaration(
                x.ConstructorArguments.Length > 0 ? x.ConstructorArguments[0].Value as string : null,
                x.ConstructorArguments.Length > 1 ? x.ConstructorArguments[1].Value as string : null,
                x.NamedArguments.FirstOrDefault(n => n.Key == "EntityIdRouteParameter").Value.Value as string))
            .ToImmutableArray();
}
