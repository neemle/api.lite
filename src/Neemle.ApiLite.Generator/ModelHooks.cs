using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

internal enum IdKind
{
    Guid,
    Text,
    Int,
    Long,
}

internal sealed record ModelHookPlan(
    IReadOnlyList<ModelDeclaration> Chain, string? Question, string? Argument, string? Facts, AuditDeclaration? Audit)
{
    internal ModelDeclaration Own => Chain[0];

    internal ModelDeclaration Root => Chain[Chain.Count - 1];

    internal IEnumerable<string> Services(bool permissionAsked)
    {
        var services = new List<string>();
        if (Question is not null) services.Add(Own.Service);
        services.AddRange(Chain.Take(Chain.Count - 1).Select(m => m.Service));
        if (permissionAsked && Root.Methods.Permission is not null) services.Add(Root.Service);
        return services.Distinct(StringComparer.Ordinal);
    }
}

internal static class ModelHooks
{
    private const string GuidType = "global::System.Guid";

    internal static ModelHookPlan? Plan(ApiGenerator.Action action, ModelDeclarations declarations) =>
        action.ModelHookRuns
            ? Plan(action.HookTokens[0], action.Gates, action.PermissionDenialAudits, declarations)
            : null;

    internal static EquatableArray<string> HookTokens(bool skipsGates, EquatableArray<string> routeTokens) =>
        skipsGates ? EquatableArray<string>.Empty : routeTokens;

    internal static bool Runs(bool authorize, EquatableArray<string> hookTokens) => authorize && hookTokens.Length > 0;

    internal static bool Forbids(ActionSecurity.Security security, ModelDeclarations declarations)
    {
        var tokens = HookTokens(security.SkipResourceGates, security.ModelTokens);
        return security.Permission is not null
            || Runs(security.Authorize, tokens)
            && Plan(tokens[0], security.Gates, security.DenialAudits, declarations)
                is { Question: not null } or { Chain.Count: > 1 };
    }

    // The plan of the model hook that runs for an action with this security, or null where none does.
    internal static ModelHookPlan? Plan(ActionSecurity.Security security, ModelDeclarations declarations)
    {
        var tokens = HookTokens(security.SkipResourceGates, security.ModelTokens);
        return Runs(security.Authorize, tokens)
            ? Plan(tokens[0], security.Gates, security.DenialAudits, declarations)
            : null;
    }

    private static ModelHookPlan? Plan(
        string token, EquatableArray<GateUse> gates,
        EquatableArray<ApiGenerator.PermissionDenialAuditDeclaration> audits, ModelDeclarations declarations)
    {
        var own = declarations.Find(token)!;
        var gate = gates.FirstOrDefault(g => string.Equals(g.Model, own.Token, StringComparison.OrdinalIgnoreCase));
        var hostGate = gate is null
            ? null
            : declarations.Gates.First(g => g.Attribute == gate.Attribute && g.Model == gate.Model);
        var methods = own.Methods;
        var active = hostGate is not null || methods.Reach is not null || methods.ParentOf is not null
            || methods.Permission is not null || declarations.Facts is not null || !IsGuid(own.IdType)
            || (declarations.Audit is not null && !audits.IsDefaultOrEmpty);
        if (!active) return null;
        var chain = new List<ModelDeclaration> { own };
        while (chain[chain.Count - 1].Parent is { } parent) chain.Add(declarations.Find(parent)!);
        return new ModelHookPlan(
            chain, hostGate?.Method ?? methods.Reach, hostGate is { TakesArgument: true } ? gate!.Argument : null,
            declarations.Facts?.Type, declarations.Audit);
    }

    internal static bool IsGuid(string idType) => idType == GuidType;

    internal static IdKind Kind(string idType) => idType switch
    {
        "string" => IdKind.Text,
        "int" => IdKind.Int,
        "long" => IdKind.Long,
        _ => IdKind.Guid,
    };

    internal static string Plain(string type) => type.Substring("global::".Length);

    internal static bool Hooks(ModelHookPlan plan, string token) =>
        string.Equals(plan.Own.Token, token, StringComparison.OrdinalIgnoreCase);
}
