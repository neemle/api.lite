using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UndeclaredLibraryModel
{
    private sealed partial class Search
    {
        private const string Unscoped = "mark the tool [McpAccess(McpAccessClass.Unscoped, Reason = ...)]";

        internal void Tool(IMethodSymbol tool)
        {
            if (Referenced.Count == 0 || Accesses(tool).Any(IsUnscoped)) return;
            foreach (var (path, name, argument) in ToolArguments.Of(tool))
                if (!Own.ContainsKey(name) && Referenced.TryGetValue(name, out var by))
                    Found.Add(
                        $"{scope.Name(tool)}: parameter '{path}' names '{by.Token}', a model assembly {by.Assembly} "
                        + "declares," + Silent + Remedy(tool, by.Token, argument));
        }

        private string Remedy(IMethodSymbol tool, string token, string? argument)
        {
            var bound = argument is null
                ? null
                : $"[McpAccess(McpAccessClass.Bound, Model = \"{token}\", Arg = \"{argument}\")]";
            if (scope.IsOwn(tool)) return OwnRemedy(tool, token, bound);
            var library = tool.ContainingAssembly.Name;
            var remove = "remove the reference to " + library;
            if (Accesses(tool).All(a => McpToolGenerator.ScopeClassName(a) == McpToolGenerator.UnscopedClass))
                return $"{library} must give the tool an [McpAccess]"
                    + (argument is null ? "" : $" (Bound to '{argument}' to have it asked)")
                    + $" and this project {Declare(token, "")}, or {remove}";
            return Declare(token, " here") + (bound is null
                ? ", or " + remove
                : $"; to have the caller asked about it, {library} must add {bound}; or {remove}");
        }

        private string OwnRemedy(IMethodSymbol tool, string token, string? bound)
        {
            var here = Declare(token, " here");
            if (!AsksAModel(tool))
                return here + " and give the tool " + (bound ?? "an [McpAccess]") + ", or " + Unscoped;
            return bound is null
                ? here
                : here + $"; to have the caller asked about it, also add {bound} beside the tool's other [McpAccess]";
        }

        private static IEnumerable<AttributeData> Accesses(IMethodSymbol tool) =>
            tool.GetAttributes().Where(a => a.ClassName() == McpToolGenerator.AccessAttribute);

        private static bool AsksAModel(IMethodSymbol tool) => Accesses(tool).Any(a =>
            McpToolGenerator.ScopeClassName(a) is McpToolGenerator.BoundClass or McpToolGenerator.ResolvedClass);

        private static bool IsUnscoped(AttributeData access) =>
            McpToolGenerator.ScopeClassName(access) == McpToolGenerator.UnscopedClass
            && access.NamedArguments.Any(n => n.Key == "Reason" && !string.IsNullOrWhiteSpace(n.Value.Value as string));
    }
}
