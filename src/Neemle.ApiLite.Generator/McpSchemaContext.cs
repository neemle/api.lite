using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

// What a walk of an envelope's schema carries from place to place (APIL-63), so the methods that write a record take
// the one value and not its four parts.
internal sealed record McpSchemaContext(
    Compilation Compilation,
    Dictionary<SyntaxTree, SemanticModel> Models,
    string MapProse,
    McpSchemaWalk Walk);
