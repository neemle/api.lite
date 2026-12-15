using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UndeclaredLibraryModel
{
    private sealed partial class Search(AccessScope scope)
    {
        private readonly Dictionary<IAssemblySymbol, ImmutableDictionary<string, string>> _declared =
            new(SymbolEqualityComparer.Default);

        private Dictionary<string, (string Token, string Assembly)>? _referenced;
        private readonly Dictionary<IAssemblySymbol, Dictionary<string, (string Route, string Token)>> _blocked =
            new(SymbolEqualityComparer.Default);

        internal List<string> Found { get; } = [];

        private ImmutableDictionary<string, string> Own => Declared(scope.Compilation.Assembly);

        private Dictionary<string, (string Token, string Assembly)> Referenced => _referenced ??= scope.Referenced
            .OrderBy(a => a.Name, StringComparer.Ordinal)
            .SelectMany(a => Declared(a).Values.Select(token => (Token: token, Assembly: a.Name)))
            .GroupBy(x => x.Token, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        private Dictionary<string, (string Route, string Token)> Blocked(IAssemblySymbol emitter)
        {
            if (_blocked.TryGetValue(emitter, out var found)) return found;
            var declared = Declared(emitter);
            return _blocked[emitter] = scope.Calls
                .Where(c => c.Rest && SymbolEqualityComparer.Default.Equals(c.Method.ContainingAssembly, emitter)
                    && !Skips(c))
                .OrderBy(c => c.Route, StringComparer.Ordinal)
                .SelectMany(c => c.Tokens!.Where(t => !declared.ContainsKey(t))
                    .Select(token => (Token: token, c.Route, Held: Held(c, declared))))
                .Where(x => x.Held is not null)
                .GroupBy(x => x.Token, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (g.First().Route, g.First().Held!), StringComparer.OrdinalIgnoreCase);
        }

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

        private static bool Skips(ServedCall call) => ApiGenerator.HasSkipResourceGates(call.Method.ContainingType);

        private static string? Held(ServedCall call, ImmutableDictionary<string, string> declared) =>
            call.Tokens!.Where(declared.ContainsKey).OrderBy(t => t, StringComparer.Ordinal).FirstOrDefault();

        private string Declare(string token, string where) =>
            Renaming(scope.Compilation.Assembly, token, "") + "declare the model" + where
            + " with [assembly: ApiLiteModel]";

        private string Renaming(IAssemblySymbol emitter, string token, string of) =>
            Blocked(emitter).TryGetValue(token, out var held)
                ? $"rename '{token}' in route '{held.Route}'{of}, which also names '{held.Token}', and then "
                : "";
    }
}
