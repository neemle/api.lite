using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;
using Gen = Neemle.ApiLite.Generator.McpToolEmit;

namespace Neemle.ApiLite.Generator;

// APIL-9: a body shape a tool binds member by member is checked by the same generated validator the REST endpoint
// calls, when and only when ValidationGenerator.HasValidator says an overload exists for the type (the one predicate
// REST asks too) and every property a rule is on is a member the wrapper binds. A refusal is the tool error with the
// validator's own text, the REST wording. A shape whose rules cannot be checked is not called and is reported with
// APILITE030 at the parameter, as a REST body is.
public sealed partial class McpToolGenerator
{
    // The expression the action receives for a body shape: the built shape itself when no call is emitted, otherwise a
    // local of the built shape whose validation is added to checks, which the wrapper writes after its admission and
    // before it calls the action.
    private CsExpression ValidatedBody(
        SourceProductionContext spc, Compilation compilation, IParameterSymbol parameter, string tool,
        INamedTypeSymbol shape, int index, CsExpression built, List<CsStatement> checks)
    {
        if (!ValidationGenerator.HasRules(shape)) return built;
        var reason = ValidationGenerator.NoValidatorReason(shape, compilation.Assembly) ?? UnboundRules(shape);
        if (reason is not null)
        {
            ReportUnchecked(spc, parameter, tool, shape, reason);
            return built;
        }
        if (!ValidationGenerator.HasValidator(shape, compilation.Assembly)) return built;
        return CallValidator(index, built, checks);
    }

    // The local, the validator's call and the refusal: the shape built, its text (null when it passes), and the tool
    // error that carries the text, as the REST endpoint answers with it.
    private CsExpression CallValidator(int index, CsExpression built, List<CsStatement> checks)
    {
        var local = $"__body{index}";
        var name = "__verr" + index;
        var error = Cs.Id(name);
        checks.Add(Cs.Var(local, built));
        // A contracts assembly that grants this one InternalsVisibleTo exposes its own internal GeneratedValidation
        // too; the call binds this compilation's class and CS0436 says so, as it does on the REST side.
        checks.Add(EndpointEmit.PragmaWarning(DirectiveAction.Disable, "CS0436"));
        checks.Add(Cs.Var(name, Gen.TypeRef("Neemle.ApiLite.Validation.GeneratedValidation")
            .Member("Validate").Call(Cs.Id(local))));
        checks.Add(EndpointEmit.PragmaWarning(DirectiveAction.Restore, "CS0436"));
        checks.Add(Guard(Gen.IsNot(error, Cs.ConstantPattern(Cs.Literal(null))),
            Cs.Return(ToolError(error, Envelope(ErrorKind("Validation"), error)))));
        return Cs.Id(local);
    }

    // The wrapper builds the shape from its positional members alone, so a rule on a property the constructor does not
    // take would read a value nothing sets and refuse every call.
    private static string? UnboundRules(INamedTypeSymbol shape)
    {
        var bound = new HashSet<string>(Positional(shape).Select(m => m.Name), System.StringComparer.Ordinal);
        var loose = ValidationGenerator.RuledProperties(shape).Where(n => !bound.Contains(n)).ToList();
        return loose.Count == 0
            ? null
            : "the tool binds the positional members of a body shape and no other, and a rule is on "
                + string.Join(", ", loose.Select(n => $"'{n}'"));
    }

    private static void ReportUnchecked(
        SourceProductionContext spc, IParameterSymbol parameter, string tool, INamedTypeSymbol shape, string reason) =>
        spc.ReportDiagnostic(Diagnostic.Create(
            ApiGenerator.UncheckedBodyValidation,
            parameter.Locations.FirstOrDefault(l => l.IsInSource) ?? Location.None,
            parameter.Name, parameter.ContainingSymbol.Name, $"tools/call {tool}", shape.ToDisplayString(), reason));
}
