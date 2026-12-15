using System;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UndeclaredLibraryModel
{
    private sealed partial class Search
    {
        internal void Route(ServedCall call)
        {
            if (Skips(call)) return;
            var emitter = call.Method.ContainingAssembly;
            var declared = Declared(emitter);
            var unasked = call.Tokens!.Where(t => !declared.ContainsKey(t) && Declarer(t, emitter) is not null)
                .OrderBy(t => t, StringComparer.Ordinal).ToList();
            var held = Held(call, declared);
            foreach (var token in unasked)
            {
                var names = $"{scope.Name(call.Method)}: route '{call.Route}' names '{token}', a model "
                    + $"{Declarer(token, emitter)} declares";
                var several = unasked.Count > 1;
                Found.Add(names + (held is not null ? Beside(token, held, emitter)
                    : scope.IsOwn(emitter) ? Mine(call, token) + (several ? One : "")
                    : Theirs(call, token) + (several ? One + " in " + emitter.Name : "")));
            }
        }

        private string? Declarer(string token, IAssemblySymbol emitter) =>
            !scope.IsOwn(emitter) && Own.ContainsKey(token) ? "this project"
            : Referenced.TryGetValue(token, out var by) ? "assembly " + by.Assembly
            : null;

        private string Beside(string token, string held, IAssemblySymbol emitter)
        {
            var own = scope.IsOwn(emitter);
            var holder = own ? "this project" : "assembly " + emitter.Name;
            var remedy = own
                ? $"Rename the route parameter '{token}', and the action parameter bound from it, to a name no model "
                    + "declares (the URL does not change), and check access to it in the action"
                : $"Rename the parameter in {emitter.Name}, or remove the reference to {emitter.Name}";
            return $", next to '{held}', a model {holder} declares; a route is asked about one model, so nobody is "
                + $"asked about '{token}'. " + remedy;
        }

        private string Mine(ServedCall call, string token) =>
            Silent + Declare(token, " here") + Signing(call.Method, "")
            + $", or, if '{token}' is not that model, rename the route parameter and the action parameter bound from it"
            + (Skippable(call.Method.ContainingType) ? ", or set SkipResourceGates" : "");

        private string Theirs(ServedCall call, string token)
        {
            var emitter = call.Method.ContainingAssembly;
            return $", but assembly {emitter.Name} generates the endpoint without it" + Never
                + Renaming(emitter, token, " of " + emitter.Name)
                + $"declare the model in {emitter.Name} with [assembly: ApiLiteModel]" + Signing(call.Method, " there")
                + $", or remove the reference to {emitter.Name}";
        }

        private static string Signing(IMethodSymbol action, string where) =>
            Authenticated(action) ? "" : " and add [Authorize] to the action" + where;

        private bool Skippable(INamedTypeSymbol controller) =>
            !ApiGenerator.VerbActions(controller).Any(a => a.Tokens.Any(Own.ContainsKey) || NeedsModel(a.Method))
            && !controller.GetMembers().OfType<IMethodSymbol>().Any(m =>
                ApiGenerator.HasAttr(m, McpToolGenerator.ToolAttribute) && McpToolGenerator.AsksAModel(m));

        private bool NeedsModel(IMethodSymbol action) =>
            scope.Declarations.Models.Length > 0 && ActionSecurity.Of(action).Permission is { } permission
            && !ApiGenerator.ReadTenantFreePermissions(scope.Compilation).Contains(permission);
    }
}
