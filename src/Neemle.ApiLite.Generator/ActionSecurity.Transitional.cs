using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class ActionSecurity
{
    private const string TenantOwnerAttribute = "Neemle.ApiLite.RequireTenantOwnerAttribute";
    private const string TenantMemberAttribute = "Neemle.ApiLite.RequireTenantMemberAttribute";
    private const string OwnerOrPermissionAttribute = "Neemle.ApiLite.RequireTenantOwnerOrPermissionAttribute";
    private const string ScopeMutateAttribute = "Neemle.ApiLite.RequireScopeMutateAttribute";

    internal sealed partial record Security
    {
        internal bool TenantOwner { get; init; }

        internal bool TenantMember { get; init; }

        internal string? OwnerOrPermission { get; init; }

        internal bool ScopeMutate { get; init; }

        internal bool TenantRole => TenantOwner || TenantMember || OwnerOrPermission is not null;

        internal int TenantPredicates =>
            (TenantOwner ? 1 : 0) + (TenantMember ? 1 : 0) + (OwnerOrPermission is not null ? 1 : 0);

        internal bool DefaultAccess => Authorize && !SkipResourceGates;

        internal bool AsksTenant => TenantRole || DefaultAccess;

        internal bool AsksScope => ScopeMutate || DefaultAccess;
    }

    internal static Security Of(IMethodSymbol method) =>
        Of(method, ModelDeclarations.Empty) with
        {
            TenantOwner = ApiGenerator.HasAttr(method, TenantOwnerAttribute),
            TenantMember = ApiGenerator.HasAttr(method, TenantMemberAttribute),
            OwnerOrPermission = ApiGenerator.HasAttr(method, OwnerOrPermissionAttribute)
                ? ApiGenerator.AttrArg(method, OwnerOrPermissionAttribute) ?? ""
                : null,
            ScopeMutate = ApiGenerator.HasAttr(method, ScopeMutateAttribute),
        };
}
