using System.Collections.Generic;
using System.Text;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class McpEnvelopeSchema
{
    // The schema of a record reached from one place of the walk. Counted by the first walk; by the second, written in
    // place unless it is a record that doubles (McpSchemaWalk.NeedsDefinition), and then as a reference to its
    // definition, which is written the first time. The definition states the properties and what is required and no
    // "type": each place states its own, which is ["object","null"] where the property is nullable, and a reference's
    // siblings apply beside it.
    internal static bool Body(
        McpSchemaContext x, INamedTypeSymbol nested, string token, out string text, out string error)
    {
        var walk = x.Walk;
        text = "";
        error = "";
        // The place's own annotation is in its type token; the walk tells records apart by what their type arguments
        // say (Box<Addr?> and Box<Addr> are two records), so the record itself carries none.
        nested = (INamedTypeSymbol)nested.WithNullableAnnotation(NullableAnnotation.None);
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

    // The schema of a record as text, for the walk that writes it somewhere other than in place
    // (Body above, McpSchemaWalk).
    private static bool Whole(
        McpSchemaContext x, INamedTypeSymbol type, string typeToken, out string text, out string error)
    {
        var sb = new StringBuilder();
        var written = Object(x.Compilation, x.Models, x.MapProse, type, typeToken, x.Walk, sb, out error);
        text = sb.ToString();
        return written;
    }

    // Whether a schema can be derived from the property's type, asked without keeping anything of the answer: the walk
    // neither counts a place nor defines a record while it asks.
    private static bool Derivable(
        Compilation c, Dictionary<SyntaxTree, SemanticModel> models, string mapProse,
        IPropertySymbol p, McpSchemaWalk walk)
    {
        walk.Probing++;
        try
        {
            return Derive(c, models, mapProse, p, walk, new StringBuilder(), out _);
        }
        finally
        {
            walk.Probing--;
        }
    }
}
