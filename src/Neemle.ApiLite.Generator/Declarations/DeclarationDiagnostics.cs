using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class DeclarationDiagnostics
{
    internal static readonly DiagnosticDescriptor DuplicateDeclaration = new(
        "APILITE054", "A model or a gate is declared more than once",
        "The {0} '{1}' is declared more than once with [assembly: {2}]; every declaration of it is dropped, so no "
        + "gate is emitted from it",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ModelToken = new(
        "APILITE055", "A model token is not usable",
        "The model token '{0}' {1}; every model with this token is dropped, so declare one model per token, written "
        + "as an identifier",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor HostMethod = new(
        "APILITE056", "A host method named by a declaration is missing or has the wrong shape",
        "{0} of {1}: {2}; the declaration of {1} is dropped, so no gate is emitted from it",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor UnknownModel = new(
        "APILITE057", "A declaration names a model that is not declared",
        "{0} names the model '{1}', which no [assembly: ApiLiteModel] declares; the declaration is dropped",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor ParentCycle = new(
        "APILITE058", "The Parent declarations of some models form a cycle",
        "The Parent declarations form the cycle {0}, so none of these models has a root; the models are dropped",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor FactsType = new(
        "APILITE059", "The facts type does not carry what the declared models need",
        "The facts type '{0}' {1}; the facts declaration is dropped, so no request facts are stamped",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor AuditMethod = new(
        "APILITE060", "The denial-audit method cannot be bound by parameter name",
        "The denial-audit method '{0}' of '{1}' {2}; the declaration is dropped, so no denied request is audited",
        "ApiLite", DiagnosticSeverity.Error, true);

    internal static readonly DiagnosticDescriptor WriteAuditMethod = new(
        "APILITE061", "The write-audit method cannot be bound by parameter name",
        "The write-audit method '{0}' of '{1}' {2}; the declaration is dropped, so no write is audited",
        "ApiLite", DiagnosticSeverity.Error, true);

    private static readonly Dictionary<string, DiagnosticDescriptor> ById = new[]
    {
        DuplicateDeclaration, ModelToken, HostMethod, UnknownModel, ParentCycle, FactsType, AuditMethod,
        WriteAuditMethod,
    }.ToDictionary(d => d.Id);

    internal static IReadOnlyCollection<DiagnosticDescriptor> All => ById.Values;

    internal static IEnumerable<Diagnostic> ToDiagnostics(ModelDeclarations declarations) =>
        declarations.Problems.Select(p => Diagnostic.Create(
            ById[p.Id], p.Where.ToLocation(), p.Arguments.Cast<object>().ToArray()));

    internal static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown) =>
        context.RegisterApiLiteOutput(DeclarationProvider.Read(context, standDown), static (spc, declarations) =>
        {
            foreach (var diagnostic in ToDiagnostics(declarations)) spc.ReportDiagnostic(diagnostic);
        });
}
