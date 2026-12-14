using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    internal const string NobodyAuthenticated = "the tool authenticates nobody; add [Authorize], or remove the gate";

    internal const string NobodyAsked = "the tool authenticates nobody, so its model is never asked; add [Authorize], "
        + "or declare it Unscoped";

    private const string Read = "and a gate is read from the action or tool method only; put it on that method";

    private const string OnAType = "it is on a type, and a gate is read from a method only; put it on each action or "
        + "tool, or remove it";

    private const string Overridden = "it is on an overridden or implemented method, " + Read;
    private const string OnASignature = "it is on a parameter or return value, " + Read;
    private const string OnTheAssembly = "it is on the assembly, " + Read;
    private const string OnTheModule = "it is on the module, " + Read;

    private const string NotServed = "it is not on an action or tool the generator serves (a verb or [McpTool] is not "
        + "inherited), " + Read + ", or remove it";

    private const string Uncarried = "it is on an overridden, implemented or overriding declaration, and the served "
        + "method does not carry it; put it on that method";

    private const string ToolUndeclared = "its assembly declares it with [assembly: ApiLiteGate] but this project, "
        + "which generates the tool, does not; declare it here";

    internal static readonly DiagnosticDescriptor NeverAsked = new(
        "APILITE063", "An access attribute is written where nothing reads it",
        "{0}: the gate attribute [{1}] is never asked: {2}",
        "ApiLite", DiagnosticSeverity.Error, isEnabledByDefault: true);

    private sealed record Finding(string Carrier, string Gate, string Why, DeclarationLocation? Site);

    private enum Place { Method, Signature, Type, Assembly, Module, Other }

    private sealed record Use(
        INamedTypeSymbol Class, ISymbol Target, Place Place, AttributeData? Data, DeclarationLocation? Site);

    internal static void Register(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<bool> standDown,
        IncrementalValueProvider<ModelDeclarations> declarations) =>
        context.RegisterApiLiteOutput(
            context.CompilationProvider.Combine(declarations).ReadUnlessStoodDown(
                standDown,
                static (pair, cancellation) => new Search(pair.Left, pair.Right).Run(cancellation),
                EquatableArray<Finding>.Empty),
            Report);

    private static void Report(SourceProductionContext spc, EquatableArray<Finding> findings)
    {
        foreach (var finding in findings)
            spc.ReportDiagnostic(Diagnostic.Create(
                NeverAsked, finding.Site?.ToLocation(), finding.Carrier, finding.Gate, finding.Why));
    }

    internal static bool IsOwn(Compilation compilation, ISymbol symbol) => SymbolEqualityComparer.Default.Equals(
        symbol as IAssemblySymbol ?? symbol.ContainingAssembly, compilation.Assembly);

    internal static string Name(Compilation compilation, ISymbol carrier)
    {
        var name = Bare(carrier);
        return carrier is IAssemblySymbol or IModuleSymbol || IsOwn(compilation, carrier)
            ? name
            : name + " (assembly " + carrier.ContainingAssembly.Name + ")";
    }

    private static string Bare(ISymbol symbol) => symbol switch
    {
        IAssemblySymbol assembly => assembly.Name,
        IModuleSymbol module => module.ContainingAssembly.Name,
        IMethodSymbol { MethodKind: MethodKind.AnonymousFunction } lambda =>
            Bare(lambda.ContainingSymbol) + " (lambda)",
        IMethodSymbol { MethodKind: MethodKind.LocalFunction } local => Bare(local.ContainingSymbol) + "." + local.Name,
        IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.ExplicitInterfaceImplementation } method =>
            method.ContainingType.ToDisplayString() + "." + method.Name,
        _ => symbol.ToDisplayString(),
    };

    private static bool IsIdentity(INamedTypeSymbol type) => type.ToDisplayString() is
        ActionSecurity.AuthorizeAttribute or ParameterRoles.CurrentUserAttribute or ParameterRoles.CurrentPatAttribute;

    private static bool IsPermission(INamedTypeSymbol type) =>
        type.ToDisplayString() == ActionSecurity.PermissionAttribute;

    private sealed partial class Search
    {
        private readonly Compilation _compilation;
        private readonly HashSet<string> _declared;
        private readonly Served _served;
        private readonly ImmutableArray<Finding>.Builder _found = ImmutableArray.CreateBuilder<Finding>();
        private readonly HashSet<(string, string, string)> _reported = [];

        internal Search(Compilation compilation, ModelDeclarations declarations)
        {
            _compilation = compilation;
            _declared = new HashSet<string>(declarations.Gates.Select(g => g.Attribute), StringComparer.Ordinal);
            _served = new Served(compilation, Calls(compilation, declarations));
        }

        internal EquatableArray<Finding> Run(CancellationToken cancellation)
        {
            Sweep(cancellation);
            foreach (var call in _served.All)
            {
                cancellation.ThrowIfCancellationRequested();
                Walk(call);
            }

            return _found.ToImmutable();
        }

        private void Judge(Use use, Call? walked)
        {
            if (IsIdentity(use.Class)) Inherited(use);
            else if (Match(use, walked) is { } gate)
                foreach (var (carrier, why) in Places(use))
                    Add(carrier, use, gate.Exact ? why : Derived(gate.Declared));
        }

        private (string Declared, bool Exact)? Match(Use use, Call? walked)
        {
            if (IsPermission(use.Class)) return (ActionSecurity.PermissionAttribute, true);
            var family = Family(use, walked);
            for (var at = use.Class; at is not null; at = at.BaseType)
            {
                var name = SymbolNames.MetadataName(at);
                if (family.Contains(name)) return (name, SymbolEqualityComparer.Default.Equals(at, use.Class));
            }

            return null;
        }

        private HashSet<string> Family(Use use, Call? walked)
        {
            var family = new HashSet<string>(_declared, StringComparer.Ordinal);
            family.UnionWith(DeclaredBy(use.Target as IAssemblySymbol ?? use.Target.ContainingAssembly));
            if (walked is not null) family.UnionWith(walked.Declared);
            var method = use.Target as IMethodSymbol ?? use.Target.ContainingSymbol as IMethodSymbol;
            if (method is null) return family;
            foreach (var call in _served.Of(method).Concat(_served.Around(method).Select(r => r.Call)))
                family.UnionWith(call.Declared);
            return family;
        }

        private static string Derived(string declared)
        {
            var gate = GateDiagnostics.Display(declared);
            return "it derives from the gate attribute [" + gate + "], and a gate is matched by its exact class; "
                + "declare it with [assembly: ApiLiteGate] or apply [" + gate + "]";
        }

        private IEnumerable<(ISymbol Carrier, string Why)> Places(Use use) => use.Place switch
        {
            Place.Method => OnMethod(use, (IMethodSymbol)use.Target),
            Place.Signature => OnSignature(use),
            Place.Type => [(use.Target, OnAType)],
            Place.Assembly => [(use.Target, OnTheAssembly)],
            Place.Module => [(use.Target, OnTheModule)],
            _ => [(use.Target, NotServed)],
        };

        private IEnumerable<(ISymbol, string)> OnMethod(Use use, IMethodSymbol method)
        {
            var calls = _served.Of(method);
            foreach (var call in calls.Where(c => !Honours(c, use.Class)))
                yield return (method, call.Rest ? ActionUndeclared(method) : ToolUndeclared);
            var around = _served.Around(method);
            foreach (var relation in Lacking(around, calls.Count > 0, use))
                yield return relation.Behind ? (relation.Call.Method, Overridden) : (method, NotServed);
            if (calls.Count == 0 && around.Count == 0) yield return (method, NotServed);
        }

        private IEnumerable<(ISymbol, string)> OnSignature(Use use)
        {
            if ((use.Target as IMethodSymbol ?? use.Target.ContainingSymbol as IMethodSymbol) is not { } method)
            {
                yield return (use.Target.ContainingSymbol, OnASignature);
                yield break;
            }

            var calls = _served.Of(method);
            var around = _served.Around(method);
            if (calls.Count > 0 || around.Count == 0) yield return (method, OnASignature);
            foreach (var relation in Lacking(around, calls.Count > 0, use))
                yield return (relation.Behind ? relation.Call.Method : method, OnASignature);
        }

        private static bool Honours(Call call, INamedTypeSymbol type) =>
            IsPermission(type) || call.Declared.Contains(SymbolNames.MetadataName(type));

        private static string ActionUndeclared(IMethodSymbol method) =>
            "assembly " + method.ContainingAssembly.Name + " generates the endpoint and does not declare it with "
            + "[assembly: ApiLiteGate]; declare the model and the gate there";

        private static IEnumerable<Relation> Lacking(IReadOnlyList<Relation> around, bool served, Use use) =>
            around.Where(r => (!served || r.Behind) && !Carries(r.Call.Method, use));

        private static bool Carries(IMethodSymbol method, Use use) => ActionSecurity.Honoured(method).Any(own =>
            SymbolEqualityComparer.Default.Equals(own.AttributeClass, use.Class)
            && own.ConstructorArguments.SequenceEqual(use.Data!.ConstructorArguments));

        private void Inherited(Use use)
        {
            if (use.Class.ToDisplayString() != ActionSecurity.AuthorizeAttribute) OnIdentity(use);
            else if (use.Target is INamedTypeSymbol type) OnDerivingType(type, use);
            else if (use.Target is IMethodSymbol method) Missing(method, use, served => !Authenticated(served));
        }

        private void OnIdentity(Use use)
        {
            if (use.Target is not IParameterSymbol { ContainingSymbol: IMethodSymbol method } parameter) return;
            Missing(method, use, served => !served.Parameters[parameter.Ordinal].GetAttributes()
                .Any(own => SymbolEqualityComparer.Default.Equals(own.AttributeClass, use.Class)));
        }

        private void Missing(IMethodSymbol method, Use use, Func<IMethodSymbol, bool> lacks)
        {
            var served = _served.Of(method).Count > 0;
            foreach (var relation in _served.Around(method).Where(r => (!served || r.Behind) && lacks(r.Call.Method)))
                Add(relation.Call.Method, use, Uncarried);
        }

        private void OnDerivingType(INamedTypeSymbol type, Use use)
        {
            foreach (var call in _served.All)
                if (_served.Inherits(type, call.Method) && !Authenticated(call.Method))
                    Add(call.Method, use, Uncarried);
        }

        private static bool Authenticated(IMethodSymbol method) => ActionSecurity.Of(method).Authorize;

        private void Add(ISymbol carrier, Use use, string why)
        {
            var name = Name(_compilation, carrier);
            var gate = GateDiagnostics.Display(SymbolNames.MetadataName(use.Class));
            if (_reported.Add((name, gate, why))) _found.Add(new Finding(name, gate, why, use.Site));
        }
    }
}
