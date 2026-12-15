using System;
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
            var named = ToolArguments.Of(tool).OrderBy(x => x.Argument is null)
                .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First());
            foreach (var (path, name, argument) in named)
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
            return scope.IsOwn(tool) ? OwnRemedy(tool, token, bound) : LibraryRemedy(tool, token, argument, bound);
        }

        private string OwnRemedy(IMethodSymbol tool, string token, string? bound)
        {
            var here = Declare(token, " here");
            var signed = Authenticated(tool);
            if (McpToolGenerator.AsksAModel(tool))
                return here + (signed ? "" : " and add [Authorize]") + (bound is null
                    ? ""
                    : $"; to have the caller asked about it, also add {bound} beside the tool's other [McpAccess]");
            var access = bound ?? "an [McpAccess]";
            if (Accesses(tool).Any())
                return (Gated(tool) ? "" : "give its Unscoped [McpAccess] a Reason, or ") + here
                    + " and replace it with " + access + (signed ? "" : " and add [Authorize]");
            return here + " and give the tool " + access + (signed ? "" : " and [Authorize]")
                + (Gated(tool) ? "" : ", or " + Unscoped);
        }

        private string LibraryRemedy(IMethodSymbol tool, string token, string? argument, string? bound)
        {
            var library = tool.ContainingAssembly.Name;
            var remove = "remove the reference to " + library;
            var signed = Authenticated(tool);
            if (McpToolGenerator.AsksAModel(tool))
                return Declare(token, " here") + (signed ? "" : $", {library} must add [Authorize]") + (bound is null
                    ? ", or " + remove
                    : $"; to have the caller asked about it, {library} must add {bound}; or {remove}");
            var reasonless = Accesses(tool).Any();
            if (reasonless && !Gated(tool))
                return $"{library} must give its Unscoped [McpAccess] a Reason, or {remove}";
            var rest = (argument is null ? "" : $" (Bound to '{argument}' to have it asked)")
                + $" and this project {Declare(token, "")}, or {remove}";
            var give = reasonless ? "replace its Unscoped [McpAccess] with another" : "give the tool an [McpAccess]";
            if (signed) return $"{library} must {give}{rest}";
            return Gated(tool)
                ? $"{library} must add [Authorize] and {give}{rest}"
                : $"{library} must {Unscoped}, or add [Authorize] and an [McpAccess]{rest}";
        }

        private bool Gated(IMethodSymbol tool) => tool.GetAttributes()
            .Any(a => a.AttributeClass is { } type && scope.Family.Match(type) is not null);

        private static bool Authenticated(IMethodSymbol method) => ActionSecurity.Of(method).Authorize;

        private static IEnumerable<AttributeData> Accesses(IMethodSymbol tool) =>
            tool.GetAttributes().Where(a => a.ClassName() == McpToolGenerator.AccessAttribute);

        private static bool IsUnscoped(AttributeData access) =>
            McpToolGenerator.ScopeClassName(access) == McpToolGenerator.UnscopedClass
            && access.NamedArguments.Any(n => n.Key == "Reason" && !string.IsNullOrWhiteSpace(n.Value.Value as string));
    }
}
