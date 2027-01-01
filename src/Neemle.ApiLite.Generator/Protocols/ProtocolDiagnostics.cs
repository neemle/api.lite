using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class ProtocolDiagnostics
{
    internal static readonly DiagnosticDescriptor CannotCarry = new(
        "APILITE069", "A protocol cannot carry a declaration",
        "{0} cannot be carried by {1}: {2}",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static Diagnostic Refusal(DeclarationLocation site, string what, string protocol, string reason) =>
        Diagnostic.Create(CannotCarry, site.ToLocation(), what, protocol, reason);
}
