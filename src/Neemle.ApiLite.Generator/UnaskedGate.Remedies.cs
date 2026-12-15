using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private sealed partial class Search
    {
        private string Undeclared(ServedCall call, INamedTypeSymbol type)
        {
            if (scope.IsOwn(call.Method)) return Here(call, type);
            var assembly = call.Method.ContainingAssembly.Name;
            return (call.Rest ? There(call, type) : Here(call, type)) + ", or remove the reference to " + assembly;
        }

        private string There(ServedCall call, INamedTypeSymbol type) =>
            "assembly " + call.Method.ContainingAssembly.Name + " generates the endpoint and does not declare it with "
            + "[assembly: ApiLiteGate]" + Declaring(call, type, " there", "");

        private string Here(ServedCall call, INamedTypeSymbol type)
        {
            var library = scope.IsOwn(call.Method) ? "" : " in " + call.Method.ContainingAssembly.Name;
            return "assembly " + scope.Family.Declarer(type) + " declares it with [assembly: ApiLiteGate] but this "
                + "project, which generates the call, does not" + Declaring(call, type, " here", library);
        }

        private string Declaring(ServedCall call, INamedTypeSymbol type, string place, string library)
        {
            var model = scope.Family.Model(scope.Family.Match(type)!);
            return call.Rest && Unaskable(call, model) is { } why
                ? "; this action cannot ask it, because " + why + ", so " + Elsewhere(call, type, model, place)
                : "; declare the model and the gate" + place + Besides(call, model, library);
        }

        private string? Unaskable(ServedCall call, string model)
        {
            if (Held(call, model) is { } held)
                return "its route names '" + held + "', a declared model, and a route is asked about one model";
            var gates = call.Method.GetAttributes()
                .Count(a => a.AttributeClass is { } gate && scope.Family.Match(gate) is not null);
            return gates > 1 ? "it carries more than one gate, and an action is asked one" : null;
        }

        private IEnumerable<AttributeData> Models =>
            scope.Referenced.Prepend(scope.Compilation.Assembly).SelectMany(ModelsOf);

        private static IEnumerable<AttributeData> ModelsOf(IAssemblySymbol assembly) =>
            assembly.GetAttributes().Where(a => a.ClassName() == DeclarationAttributes.Model);

        private static HashSet<string> Tokens(IEnumerable<AttributeData> models) =>
            new(models.Select(a => a.Text(0)!), StringComparer.OrdinalIgnoreCase);

        private string? Held(ServedCall call, string model)
        {
            var declared = Tokens(Models);
            var parents = Chain(model);
            return call.Tokens!
                .Where(t => !Named(t, model) && declared.Contains(t))
                .OrderBy(t => parents.Contains(t))
                .ThenBy(t => t, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        private HashSet<string> Chain(string model)
        {
            var parents = Models.ToLookup(
                a => a.Text(0)!, a => $"{a.NamedArguments.FirstOrDefault(n => n.Key == "Parent").Value.Value}",
                StringComparer.OrdinalIgnoreCase);
            var chain = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var at = model; chain.Add(at);) at = parents[at].FirstOrDefault() ?? "";
            return chain;
        }

        private string Preparing(ServedCall call, string model)
        {
            var own = Tokens(ModelsOf(call.Method.ContainingAssembly));
            var chain = Chain(model);
            var added = call.Tokens!.Where(t => chain.Contains(t) && !own.Contains(t)).ToList();
            var held = call.Tokens!.Any(own.Contains);
            var kept = held ? null : added.OrderByDescending(t => Named(t, model)).FirstOrDefault();
            var renames = string.Concat(added.Where(t => t != kept).Select(t => ", rename '" + t + "' in this route"));
            return Authenticated(call.Method) || (!held && kept is null)
                ? renames
                : renames + ", add [Authorize] to this action";
        }

        private static bool Named(string left, string right) =>
            string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

        private string Elsewhere(ServedCall call, INamedTypeSymbol type, string model, string place)
        {
            var declare = "declare the model and the gate" + place + Preparing(call, model);
            var tool = _served.Of(call.Method).FirstOrDefault(c => !c.Rest);
            if (tool is null)
                return "remove the gate from this action, or " + declare
                    + " and put the gate on an action of its own that has [Authorize], no SkipResourceGates and a "
                    + "route naming '" + model + "' and no other declared model";
            var split = declare + ", serve the tool from a method of its own that keeps the gate, and remove it from "
                + "this action";
            return Honours(tool, type) ? split : "remove the gate from this action, or " + split;
        }

        private string Besides(ServedCall call, string model, string where)
        {
            var needs = new List<string>();
            if (!Authenticated(call.Method)) needs.Add("[Authorize]");
            if (call.Rest && !call.Tokens!.Any(t => Named(t, model))) needs.Add("a route that names '" + model + "'");
            if (!call.Rest && !McpToolGenerator.Asked(call.Method).Any(t => Named(t, model)))
                needs.Add(Asking(model));
            var given = needs.Count == 0
                ? ""
                : " and give the " + (call.Rest ? "action " : "tool ") + string.Join(" and ", needs) + where;
            return call.Rest && ApiGenerator.HasSkipResourceGates(call.Method.ContainingType)
                ? given + ", and remove SkipResourceGates from its controller" + where
                : given;
        }
    }
}
