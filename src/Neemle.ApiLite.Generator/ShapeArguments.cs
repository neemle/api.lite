using System.Collections.Generic;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// What the check of an MCP body shape needs beside the shape itself: the argument names of its renamed members, and the
// lists a call must send, each as its member name and argument name, under the parameter ordinal that names the locals.
internal sealed record ShapeArguments(
    CsExpression[] Renamed, int Ordinal, IReadOnlyList<(string Member, string Argument)> Lists);
