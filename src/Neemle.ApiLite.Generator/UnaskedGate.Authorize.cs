using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private static string Unprotected(string what) =>
        "it is not on an action or tool the generator serves, so ApiLite protects no call of this " + what
        + "; protect the mapping yourself, serve it as an [ApiController] action with [Authorize], or put "
        + "[Authorize] on the action or tool that calls it, and then remove this one";

    private sealed partial class Search
    {
        private void OnAuthorizedMethod(IMethodSymbol method, Use use)
        {
            if (_served.Of(method).Count > 0 || _served.Around(method).Count > 0)
                Missing(method, use, served => !Authenticated(served));
            else if (!_served.ReplacedByNew(method))
                Add(method, use, RecordAction(method) ? RecordMethod(method.ContainingType) : Unprotected("method"));
        }

        private void OnAuthorizedType(INamedTypeSymbol type, Use use)
        {
            var binding = Bound.Binding(type.OriginalDefinition);
            if (binding.Count > 0) OnBoundType(type, use, binding);
            else if (!_served.Reads(type) && !type.IsAbstract) OnInertType(type, use);
        }

        private void OnBoundType(INamedTypeSymbol type, Use use, IReadOnlyList<ServedCall> binding)
        {
            var name = type.ToDisplayString();
            foreach (var call in binding.Where(c => !Authenticated(c.Method)))
            {
                var assembly = call.Method.ContainingAssembly.Name;
                var removal = _served.Declares(type) ? "bind a type that does not carry it" : "remove it from " + name;
                var remedy = scope.IsOwn(call.Method)
                    ? "put [Authorize] on the action or its controller, or " + removal
                    : "put [Authorize] on the method or its class in " + assembly + ", or remove the reference to "
                        + assembly;
                Add(call.Method, use, "it is on " + name + ", a type this call binds from the request, and "
                    + "[Authorize] is read from the action or tool method and its class only; " + remedy);
            }
        }

        private void OnInertType(INamedTypeSymbol type, Use use)
        {
            var open = _served.InheritedBy(type).Where(c => !Authenticated(c.Method)).ToList();
            foreach (var call in open) Add(type, use, Inert(type, call));
            // The access of an event type is read from the type itself.
            if (open.Count == 0 && scope.IsOwn(type) && !McpEventDeclarations.Carries(type))
                Add(type, use, RecordActions(type).Any() ? RecordClass(type) : Unprotected("class"));
        }

        private string Inert(INamedTypeSymbol type, ServedCall call)
        {
            var name = type.ToDisplayString();
            return name + " declares no action or tool of its own, and a verb or [McpTool] is not inherited, so it "
                + "protects nothing and " + scope.Name(call.Method) + " stays public; remove it from " + name
                + ", or declare on " + name + " the " + (type.IsRecord ? "tool" : "action or tool")
                + " it is to protect"
                + (scope.IsOwn(type) ? "" : "; fix that assembly or remove the reference");
        }
    }
}
