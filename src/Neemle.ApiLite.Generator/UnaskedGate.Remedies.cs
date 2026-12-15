using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private sealed partial class Search
    {
        private string Undeclared(ServedCall call, INamedTypeSymbol type) =>
            call.Rest && !scope.IsOwn(call.Method) ? There(call, type) : Here(call, type);

        private string There(ServedCall call, INamedTypeSymbol type) =>
            "assembly " + call.Method.ContainingAssembly.Name + " generates the endpoint and does not declare it with "
            + "[assembly: ApiLiteGate]; declare the model and the gate there" + Besides(call, type, "");

        private string Here(ServedCall call, INamedTypeSymbol type)
        {
            var library = scope.IsOwn(call.Method) ? "" : " in " + call.Method.ContainingAssembly.Name;
            return "assembly " + scope.Family.Declarer(type) + " declares it with [assembly: ApiLiteGate] but this "
                + "project, which generates the call, does not; declare the model and the gate here"
                + Besides(call, type, library);
        }

        private string Besides(ServedCall call, INamedTypeSymbol type, string where)
        {
            var model = scope.Family.Model(scope.Family.Match(type)!);
            var needs = new List<string>();
            if (!Authenticated(call.Method)) needs.Add("[Authorize]");
            if (call.Rest && !call.Tokens!.Contains(model, StringComparer.OrdinalIgnoreCase))
                needs.Add("a route that names '" + model + "'");
            if (!call.Rest && !McpToolGenerator.Asked(call.Method).Contains(model, StringComparer.OrdinalIgnoreCase))
                needs.Add(Asking(model));
            return needs.Count == 0
                ? ""
                : " and give the " + (call.Rest ? "action " : "tool ") + string.Join(" and ", needs) + where;
        }
    }
}
