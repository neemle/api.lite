using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UndeclaredLibraryModel
{
    internal static readonly DiagnosticDescriptor NeverAsked = new(
        "APILITE064", "A served call names a model that the project generating it does not declare",
        "{0}", "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private const string Never = ", so its caller is never asked about that model; ";

    private const string Silent = " but this project, which generates the call, does not" + Never;

    private const string One = "; a route is asked about one model, so declare only the one this route is about and "
        + "rename the others";

    internal static void Report(SourceProductionContext spc, EquatableArray<string> findings)
    {
        foreach (var finding in findings)
            spc.ReportDiagnostic(Diagnostic.Create(NeverAsked, null, finding));
    }

    internal static EquatableArray<string> Find(AccessScope scope, CancellationToken cancellation)
    {
        var search = new Search(scope);
        foreach (var call in scope.Calls)
        {
            cancellation.ThrowIfCancellationRequested();
            if (call.Rest) search.Route(call);
            else if (scope.Hosts) search.Tool(call.Method);
        }

        return search.Found.Distinct().ToImmutableArray();
    }
}
