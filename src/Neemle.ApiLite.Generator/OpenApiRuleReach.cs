using System;
using System.Collections.Generic;
using System.Linq;

namespace Neemle.ApiLite.Generator;

// Which components of the document state their rules. A rule is published only where the server checks it: a component
// is checked only if every way to it from every published body is, that is the body of a type with a validator, or a
// [Valid] member of a checked type. One that is also reached any other way, and everything below it, states none.
internal static class OpenApiRuleReach
{
    // The component ids a schema fragment refers to: the parts between its U+0001 marks.
    internal static IEnumerable<string> Referenced(string fragment) =>
        fragment.Split('\u0001').Where((_, index) => index % 2 == 1);

    // The ids reached from an unchecked reach, over every reference of every component.
    internal static HashSet<string> Below(
        IEnumerable<string> unproven, IEnumerable<(string From, string To)> references)
    {
        var next = references.ToLookup(reference => reference.From, reference => reference.To, StringComparer.Ordinal);
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(unproven);
        while (pending.Count > 0)
        {
            var id = pending.Pop();
            if (!reached.Add(id)) continue;
            foreach (var to in next[id].Take(0)) pending.Push(to);
        }

        return reached;
    }
}
