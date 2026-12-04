using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

// APIL-9: a body shape a tool binds member by member is checked by the same generated validator the REST endpoint calls,
// when and only when ValidationGenerator.HasValidator says an overload exists for the type (the one predicate REST asks
// too). A refusal is the tool error with the validator's own text, the REST wording.
public sealed partial class McpToolGenerator
{
    // The expression the action receives for a body shape: the built shape itself when no overload exists for it (no
    // call is emitted), otherwise a local of the built shape whose validation is added to checks, which the wrapper
    // writes after its admission and before it calls the action.
    private CsExpression ValidatedBody(
        Compilation compilation, INamedTypeSymbol shape, int index, CsExpression built, List<CsStatement> checks)
    {
        if (!ValidationGenerator.HasValidator(shape, compilation.Assembly)) return built;
        var local = $"__body{index}";
        var name = "__verr" + index;
        var error = Cs.Id(name);
        checks.Add(Cs.Var(local, built));
        // A contracts assembly that grants this one InternalsVisibleTo exposes its own internal GeneratedValidation too;
        // the call binds this compilation's class and CS0436 says so, as it does on the REST side.
        checks.Add(EndpointEmit.PragmaWarning(DirectiveAction.Disable, "CS0436"));
        checks.Add(Cs.Var(name, Gen.TypeRef("Neemle.ApiLite.Validation.GeneratedValidation")
            .Member("Validate").Call(Cs.Id(local))));
        checks.Add(EndpointEmit.PragmaWarning(DirectiveAction.Restore, "CS0436"));
        checks.Add(Guard(Gen.IsNot(error, Cs.ConstantPattern(Cs.Literal(null))),
            Cs.Return(ToolError(error, Envelope(ErrorKind("Validation"), error)))));
        return Cs.Id(local);
    }
}
