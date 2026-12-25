using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.CSharpComposer;
using Neemle.CSharpComposer.Model;

namespace Neemle.ApiLite.Generator;

// A method that is both an endpoint and a tool holds a route or query parameter to its [ApiParam] constraints on both:
// the tool applies the endpoint's conditions to the bound argument and refuses with the endpoint's text. The checks join
// the body validator's, after authentication, admission and permission, so a refused caller learns nothing.
public sealed partial class McpToolGenerator
{
    // Whether the endpoint generator reads an action from the method.
    private static bool HasVerb(IMethodSymbol action) => ApiGenerator.VerbActions(action.ContainingType)
        .Any(read => SymbolEqualityComparer.Default.Equals(read.Method, action));

    private IEnumerable<CsStatement> ArgumentChecks(string local, string name, string queryType, ApiParamDoc doc)
    {
        var value = Cs.Id(local);
        var many = queryType == "multi";
        if (doc.Single && many && name.Length == 0)
            yield return Guard(
                Cs.Binary(CsOperator.GreaterThan, CsEmit.ConditionalMember(value, "Count"), Cs.Literal(1)),
                RefusedArgument(ApiParams.Repeated(name)));

        var subject = "__cv_" + name;
        var refusals = EndpointEmit.Conditions(Cs.Id(subject), name, queryType, doc)
            .Select(c => Guard(c.Condition, RefusedArgument(c.Message + ".")))
            .ToArray();
        if (refusals.Length == 0) yield break;

        // An argument that was not sent is null and is not checked; "" is.
        if (many)
        {
            yield return Guard(
                CsEmit.TypeReference("global::System.Object").Member("Equals").Call(value, Cs.Literal(null)),
                RefusedArgument(name + " is required"));
            yield return Guard(CsEmit.IsHeld(value), Cs.ForEach(subject, value, Cs.Body(refusals)));
            yield break;
        }

        // The test is on a copy: a null test on the bound local itself would make it maybe-null for the call.
        var copy = "__cs_" + name;
        yield return Cs.Block(
            Cs.Var(copy, value),
            Guard(
                CsEmit.TypeReference("global::System.Object").Member("Equals").Call(Cs.Id(copy), Cs.Literal(null)),
                RefusedArgument(name + " is required")),
            Guard(EndpointEmit.Is(Cs.Id(copy), EndpointEmit.Bound(subject)), refusals));
    }

    private CsStatement RefusedArgument(string message) => Cs.Return(Invalid(Cs.Literal(message)));
}
