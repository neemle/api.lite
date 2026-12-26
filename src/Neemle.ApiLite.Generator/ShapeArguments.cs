using System.Collections.Generic;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// What the check of an MCP body shape needs beside the shape itself: the argument names of its renamed members, the
// lists a call must send, each as its member name and argument name, and the marked members that may be null and must be
// sent, each with its argument names and binder, under the parameter ordinal that names the locals.
internal sealed record ShapeArguments(
    CsExpression[] Renamed, int Ordinal, IReadOnlyList<(string Member, string Argument)> Lists,
    IReadOnlyList<(string Member, string[] Names, string? Helper)> Marked);
