using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// What the build says about the declared event types: the cases the runtime would refuse at start-up and the build can
// see. The emitted declarations are the same with or without these, so a suppressed one still stops the start.
internal static class McpEventDiagnostics
{
    private static readonly DiagnosticDescriptor NameDeclaredTwice = new(
        "APILITE052", "Two event types declare one name",
        "{0}: each declares the event type '{1}', and names are compared without regard to case; give each a name of "
        + "its own",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NoAccess = new(
        "APILITE053", "An event type declares no access",
        "{0}: the event type declares no access; put [Authorize] or [RequirePermission] on the type",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor NoSchema = new(
        "APILITE068", "A schema of an event type cannot be derived",
        "{0}: no {1} schema of the event type can be derived: {2}",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static void Report(
        SourceProductionContext spc, Compilation c, IReadOnlyList<McpEventDeclarations.Declared> events)
    {
        // The runtime's comparison of event names (McpEventNames.Comparer), which this assembly cannot reference.
        foreach (var claimed in events.GroupBy(e => e.Name?.Trim(), StringComparer.Ordinal).Where(g => g.Count() > 1))
            spc.ReportDiagnostic(Diagnostic.Create(
                NameDeclaredTwice, Site(c, claimed.First()), claimed.Skip(1).Select(e => Site(c, e)),
                string.Join(", ", claimed.Select(Carrier)), claimed.Key));

        foreach (var declared in events)
        {
            if (declared.Access is null && events.Count == 0)
                spc.ReportDiagnostic(Diagnostic.Create(NoAccess, Site(c, declared), Carrier(declared)));
            Schema(spc, c, declared, "payload", declared.Payload);
            Schema(spc, c, declared, "arguments", declared.Input);
        }
    }

    private static void Schema(
        SourceProductionContext spc, Compilation c, McpEventDeclarations.Declared declared, string which,
        McpEventDeclarations.Schema schema)
    {
        if (schema.Json is null && which.Length == 0)
            spc.ReportDiagnostic(Diagnostic.Create(
                NoSchema, Site(c, declared), Carrier(declared), which, schema.Reason));
    }

    private static string Carrier(McpEventDeclarations.Declared declared) => declared.Type.ToDisplayString();

    // A type of a referenced assembly has no place in this source. A referenced compilation has one in its own, and a
    // diagnostic reported there makes the generator fail.
    private static Location Site(Compilation c, McpEventDeclarations.Declared declared) =>
        declared.Type.Locations.FirstOrDefault(x => x.IsInSource && c.ContainsSyntaxTree(x.SourceTree!))
        ?? Location.None;
}
