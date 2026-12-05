using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class McpEnvelopeSchema
{
    // The schema of a record reached from one place of the walk. Counted by the first walk; by the second, written in
    // place unless it is a record that doubles (McpSchemaWalk.NeedsDefinition), and then as a reference to its
    // definition, which is written the first time. The definition states the properties and what is required and no
    // "type": each place states its own, which is ["object","null"] where the property is nullable, and a reference's
    // siblings apply beside it.
    private static bool Body(
        McpSchemaContext x, INamedTypeSymbol nested, string token, out string text, out string error)
    {
        var walk = x.Walk;
        text = "";
        error = "";
        if (walk.Probing > 0) return Whole(x, nested, token, out text, out error);
        if (!walk.Emitting)
        {
            walk.Count(nested);
            if (walk.Visited(nested)) return true;
            if (!Whole(x, nested, token, out text, out error)) return false;
            walk.MarkVisited(nested);
            return true;
        }
        if (!walk.NeedsDefinition(nested)) return Whole(x, nested, token, out text, out error);
        if (!walk.HasDefinition(nested))
        {
            if (!Whole(x, nested, "", out var definition, out error)) return false;
            walk.Define(nested, definition);
        }
        text = "\"type\":" + token + ",\"$ref\":" + walk.Reference(nested);
        return true;
    }
}
