using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// The one build error of the protocols: what cannot be carried, on which protocol and why. Every later refusal of a
// protocol is this diagnostic with another reason, so no part of a protocol takes an id of its own (the lines of a
// contract baseline excepted).
internal static class ProtocolDiagnostics
{
    internal static readonly DiagnosticDescriptor CannotCarry = new(
        "APILITE069", "A protocol cannot carry a declaration",
        "{0} cannot be carried by {1}: {2}",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    internal static Diagnostic Refusal(DeclarationLocation site, string what, string protocol, string reason) =>
        Diagnostic.Create(CannotCarry, site.ToLocation(), what, protocol, reason);
}
