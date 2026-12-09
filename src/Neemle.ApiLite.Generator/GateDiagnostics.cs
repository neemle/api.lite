using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class GateDiagnostics
{
    internal static void Report(
        SourceProductionContext spc, ApiGenerator.Action action, ImmutableArray<string> exemptPermissions,
        ModelDeclarations declarations)
    {
        var tokens = action.HookTokens;
        if (tokens.Length > 1)
            spc.ReportDiagnostic(Diagnostic.Create(ApiGenerator.MoreThanOneModelToken, null, action.Route));

        if (!action.Authorize && tokens.Length > 0)
            spc.ReportDiagnostic(Diagnostic.Create(
                ApiGenerator.ModelRouteNotAuthenticated, null, action.Name, action.Route));

        if (action.Permission is { } permission
            && !exemptPermissions.Contains(permission, StringComparer.Ordinal) && !action.ModelHookRuns)
            spc.ReportDiagnostic(Diagnostic.Create(
                ApiGenerator.PermissionWithoutModel, null, action.Name, action.Route, permission));

        if (action.Gates.Count > 1)
            spc.ReportDiagnostic(Diagnostic.Create(
                ApiGenerator.BothTenantPredicateAttributes, null, action.Name, action.Route));

        ReportInert(spc, action, declarations, action.Gates.Where(g => g.ModelHasParent), ApiGenerator.InertChildModelGate);
        ReportInert(spc, action, declarations, action.Gates.Where(g => !g.ModelHasParent), ApiGenerator.InertRootModelGate);
    }

    private static void ReportInert(
        SourceProductionContext spc, ApiGenerator.Action action, ModelDeclarations declarations,
        IEnumerable<GateUse> gates, DiagnosticDescriptor descriptor)
    {
        var inert = gates.FirstOrDefault(g => !Runs(action, declarations, g));
        if (inert is not null)
            spc.ReportDiagnostic(Diagnostic.Create(
                descriptor, null, action.Name, action.Route, "[" + Display(inert.Attribute) + "]"));
    }

    private static bool Runs(ApiGenerator.Action action, ModelDeclarations declarations, GateUse gate) =>
        action.ModelHookRuns && action.HookTokens.Contains(gate.Model, StringComparer.OrdinalIgnoreCase)
        && (!ModelHooks.RuntimeGate(declarations, gate)
            || (LegacyDeclarations.GatesChildModel(gate.Attribute) ? action.HasScopeToken : action.HasTenantToken));

    private static string Display(string metadataName)
    {
        var simple = metadataName.Substring(metadataName.LastIndexOfAny(['.', '+']) + 1);
        return simple.EndsWith("Attribute", StringComparison.Ordinal) ? simple[..^"Attribute".Length] : simple;
    }
}
