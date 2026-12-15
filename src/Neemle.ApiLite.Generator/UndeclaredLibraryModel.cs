using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static class UndeclaredLibraryModel
{
    internal static readonly DiagnosticDescriptor NeverAsked = new(
        "APILITE064", "A served call names a model that the project generating it does not declare",
        "{0}", "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private const string Never = ", so its caller is never asked about that model; ";

    private const string Here = " but this project, which generates the call, does not" + Never
        + "declare the model here with [assembly: ApiLiteModel]";

    internal static void Report(SourceProductionContext spc, EquatableArray<string> findings)
    {
        foreach (var finding in findings)
            spc.ReportDiagnostic(Diagnostic.Create(NeverAsked, null, finding));
    }

    internal static EquatableArray<string> Find(AccessScope scope, CancellationToken cancellation)
    {
        var search = new Search(scope);
        foreach (var call in scope.Calls)
        {
            cancellation.ThrowIfCancellationRequested();
            if (call.Rest) search.Route(call);
            else if (scope.Hosts) search.Tool(call.Method);
        }

        return search.Found.Distinct().ToImmutableArray();
    }

    private sealed class Search(AccessScope scope)
    {
        private readonly Dictionary<IAssemblySymbol, ImmutableDictionary<string, string>> _declared =
            new(SymbolEqualityComparer.Default);

        private Dictionary<string, (string Token, string Assembly)>? _referenced;

        internal List<string> Found { get; } = [];

        private ImmutableDictionary<string, string> Own => Declared(scope.Compilation.Assembly);

        private Dictionary<string, (string Token, string Assembly)> Referenced => _referenced ??= scope.Referenced
            .OrderBy(a => a.Name, StringComparer.Ordinal)
            .SelectMany(a => Declared(a).Values.Select(token => (Token: token, Assembly: a.Name)))
            .GroupBy(x => x.Token, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        private ImmutableDictionary<string, string> Declared(IAssemblySymbol assembly)
        {
            if (!_declared.TryGetValue(assembly, out var tokens))
                _declared[assembly] = tokens = assembly.GetAttributes()
                    .Where(a => a.ClassName() == DeclarationAttributes.Model)
                    .Select(a => a.Text(0))
                    .OfType<string>()
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToImmutableDictionary(t => t, t => t, StringComparer.OrdinalIgnoreCase);
            return tokens;
        }

        internal void Route(ServedCall call)
        {
            if (ApiGenerator.HasSkipResourceGates(call.Method.ContainingType)) return;
            var assembly = call.Method.ContainingAssembly;
            var declared = Declared(assembly);
            foreach (var token in call.Tokens!.OrderBy(t => t))
            {
                if (declared.ContainsKey(token)) continue;
                var names = $"{scope.Name(call.Method)}: route '{call.Route}' names '{token}', a model ";
                if (!scope.IsOwn(assembly)) Theirs(names, token, assembly.Name);
                else if (Referenced.TryGetValue(token, out var by))
                    Found.Add(names + $"assembly {by.Assembly} declares," + Here + ", or set SkipResourceGates");
            }
        }

        private void Theirs(string names, string token, string emitter)
        {
            var by = Own.ContainsKey(token) ? "this project declares"
                : Referenced.TryGetValue(token, out var declarer) ? $"assembly {declarer.Assembly} declares"
                : null;
            if (by is not null)
                Found.Add(names + $"{by}, but assembly {emitter} generates the endpoint without it" + Never
                    + $"declare the model in {emitter} with [assembly: ApiLiteModel]");
        }

        internal void Tool(IMethodSymbol tool)
        {
            if (Referenced.Count == 0 || IsUnscoped(tool)) return;
            foreach (var (path, argument) in ToolArguments.Of(tool))
                if (!Own.ContainsKey(argument) && Referenced.TryGetValue(argument, out var by))
                    Found.Add(
                        $"{scope.Name(tool)}: parameter '{path}' names '{by.Token}', a model assembly {by.Assembly} "
                        + "declares," + Here
                        + ", or mark the tool [McpAccess(McpAccessClass.Unscoped, Reason = ...)]");
        }

        private static bool IsUnscoped(IMethodSymbol tool) => tool.GetAttributes()
            .Where(a => a.ClassName() == McpToolGenerator.AccessAttribute)
            .Any(a => McpToolGenerator.ScopeClassName(a) == McpToolGenerator.UnscopedClass);
    }
}
