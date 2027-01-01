using System.Collections.Generic;
using System.Linq;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

internal static class RefusalMasking
{
    internal static CsPattern Hidden(CsExpression kinds) => Cs.OrPattern(
        Cs.ConstantPattern(kinds.Member("NotFound")), Cs.ConstantPattern(kinds.Member("Forbidden")));

    internal static CsExpression Text(CsExpression message, CsExpression mask, IReadOnlyList<string> verbatim) =>
        verbatim.Count == 0
            ? mask
            : McpToolEmit.Conditional(
                McpToolEmit.Is(message, McpToolEmit.AnyOf(verbatim.Select(x => Cs.ConstantPattern(Cs.Literal(x))))),
                message, mask);
}
