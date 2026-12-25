using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;

namespace Neemle.ApiLite.Generator;

internal static partial class UnaskedGate
{
    private enum Kind { None, Identity, Access, Permission, Gate }

    private sealed partial class Search(AccessScope scope)
    {
        private readonly ServedIndex _served = new(scope.Compilation, scope.Calls);
        private readonly ImmutableArray<Finding>.Builder _found = ImmutableArray.CreateBuilder<Finding>();
        private readonly HashSet<(string, string, string)> _reported = [];
        private readonly Dictionary<INamedTypeSymbol, Kind> _kinds = new(SymbolEqualityComparer.Default);
        private BoundTypes? _bound;
        private CancellationToken _cancellation;

        private BoundTypes Bound => _bound ??= new BoundTypes(scope, _cancellation);

        internal EquatableArray<Finding> Run(CancellationToken cancellation)
        {
            _cancellation = cancellation;
            Sweep(cancellation);
            Walk(cancellation);
            return _found.ToImmutable();
        }

        private Kind KindOf(INamedTypeSymbol type)
        {
            if (_kinds.TryGetValue(type, out var kind)) return kind;
            return _kinds[type] = type.ToDisplayString() switch
            {
                ActionSecurity.AuthorizeAttribute or ParameterRoles.CurrentUserAttribute
                    or ParameterRoles.CurrentPatAttribute => Kind.Identity,
                McpToolGenerator.AccessAttribute => Kind.Access,
                ActionSecurity.PermissionAttribute => Kind.Permission,
                _ => scope.Family.Match(type) is null ? Kind.None : Kind.Gate,
            };
        }

        private void Judge(Use use)
        {
            switch (KindOf(use.Class))
            {
                case Kind.Identity:
                    Identity(use);
                    break;
                case Kind.Access:
                    Access(use);
                    break;
                case Kind.Permission:
                    if (!OnEventType(use)) Placed(use, "");
                    break;
                case Kind.Gate:
                    Placed(use, Derivation(use.Class));
                    break;
            }
        }

        // The access of an event type is read from the type itself, so it is asked. A type that declares a verb action
        // of its own keeps the finding: there the attribute looks like a protection of that route, and it is none.
        private static bool OnlyAnEventType(INamedTypeSymbol type) =>
            McpEventDeclarations.Carries(type) && !ApiGenerator.VerbActions(type).Any();

        // The same for the permission. A type that serves an action or a tool, or that a served class inherits or
        // derives from, keeps the finding too.
        private bool OnEventType(Use use) => use.Place == Place.Type && AskedForEvents((INamedTypeSymbol)use.Target);

        private bool AskedForEvents(INamedTypeSymbol type) =>
            OnlyAnEventType(type) && !_served.Reads(type) && !_served.InheritedBy(type).Any();

        private string Derivation(INamedTypeSymbol type)
        {
            var declared = scope.Family.Match(type)!;
            return SymbolEqualityComparer.Default.Equals(declared, type)
                ? ""
                : GateDiagnostics.Display(SymbolNames.MetadataName(declared));
        }

        private static string Matched(string gate) =>
            "it derives from the gate attribute [" + gate + "], and a gate is matched by its exact class; ";

        private string Derived(ISymbol carrier, string gate)
        {
            var matched = Matched(gate);
            var declare = "with [assembly: ApiLiteGate] or apply [" + gate + "]";
            return HostActs(carrier)
                ? matched + "declare it " + declare
                : matched + "assembly " + carrier.ContainingAssembly.Name + " must declare it " + declare;
        }

        private void Placed(Use use, string derived)
        {
            foreach (var (carrier, why, remedy) in Places(use))
                if (derived.Length == 0) Add(carrier, use, why, remedy);
                else if (Itself(use, carrier)) Add(carrier, use, Derived(carrier, derived), "", HostActs(carrier));
                else if (carrier is IMethodSymbol) Add(carrier, use, Matched(derived) + why, remedy);
                else Add(carrier, use, Matched(derived) + why + Moved(use, derived), remedy);
        }

        private bool Itself(Use use, ISymbol carrier) =>
            use.Place == Place.Method && SymbolEqualityComparer.Default.Equals(carrier, use.Target)
            && _served.Of((IMethodSymbol)carrier).Count > 0;

        private static string Moved(Use use, string declared) =>
            "; on the method, put [" + declared + "], or declare [" + GateDiagnostics.Display(
                SymbolNames.MetadataName(use.Class)) + "] with [assembly: ApiLiteGate] and put it there";

        private IEnumerable<(ISymbol Carrier, string Why, string Remedy)> Places(Use use) => use.Place switch
        {
            Place.Method => OnMethod(use, (IMethodSymbol)use.Target),
            Place.Signature => OnSignature(use),
            Place.Type => [(use.Target, OnType((INamedTypeSymbol)use.Target), "")],
            Place.Assembly => [(use.Target, OnTheAssembly, "")],
            Place.Module => [(use.Target, OnTheModule, "")],
            _ => [(use.Target, NotServed, "")],
        };

        private IEnumerable<(ISymbol, string, string)> OnMethod(Use use, IMethodSymbol method)
        {
            if (RecordAction(method)) return [(method, RecordMethod(method.ContainingType), "")];
            return OnDeclaredMethod(use, method);
        }

        private IEnumerable<(ISymbol, string, string)> OnDeclaredMethod(Use use, IMethodSymbol method)
        {
            var calls = _served.Of(method);
            foreach (var call in calls.Where(c => !Honours(c, use.Class)))
                yield return (method, Undeclared(call, use.Class), "");
            var around = _served.Around(method);
            foreach (var unanswered in Unanswered(around, use.Class, method))
                yield return unanswered;
            if (calls.Count > 0) yield break;
            foreach (var relation in around.Where(r => !r.Behind && !Same(r.Call.Method, use)))
                yield return (method, Answered(relation.Call, use.Class) ? NotServedBesideOwn : NotServed, "");
            if (around.Count == 0 && !_served.ReplacedByNew(method)) yield return (method, NotServed, "");
        }

        private IEnumerable<(ISymbol, string, string)> OnSignature(Use use)
        {
            if ((use.Target as IMethodSymbol ?? use.Target.ContainingSymbol as IMethodSymbol) is not { } method)
            {
                yield return (use.Target.ContainingSymbol, OnASignature, "");
                yield break;
            }

            if (RecordAction(method))
            {
                yield return (method, RecordSignature(method.ContainingType), "");
                yield break;
            }

            var calls = _served.Of(method);
            var around = _served.Around(method);
            if (calls.Count > 0 || (around.Count == 0 && !_served.ReplacedByNew(method)))
                yield return (method, calls.Any(c => Answered(c, use.Class)) ? OnASignatureOfOwn : OnASignature, "");
            foreach (var unanswered in Unanswered(around, use.Class, method))
                yield return unanswered;
            if (calls.Count > 0) yield break;
            foreach (var relation in around.Where(r => !r.Behind && !Same(r.Call.Method, use)))
                yield return (method, Answered(relation.Call, use.Class) ? OnASignatureOfOwn : OnASignature, "");
        }

        private IEnumerable<(ISymbol, string, string)> Unanswered(
            IReadOnlyList<ServedIndex.Relation> around, INamedTypeSymbol behind, IMethodSymbol declaration)
        {
            var kind = IsPermission(behind) ? "permission" : "gate";
            var removal = _served.Of(declaration).Count > 0 ? "" : ", or remove this one";
            foreach (var relation in around.Where(r => r.Behind && !Answered(r.Call, behind)))
                yield return (
                    relation.Call.Method,
                    "the served method carries no " + kind + " of its own; put one on it" + removal,
                    Replaceable(declaration, relation.Call.Method) ? New : "");
        }

        private static bool IsPermission(INamedTypeSymbol type) =>
            type.ToDisplayString() == ActionSecurity.PermissionAttribute;

        private static bool Honours(ServedCall call, INamedTypeSymbol type) =>
            IsPermission(type) || call.Declared.Contains(type.OriginalDefinition);

        private static bool Answered(ServedCall call, INamedTypeSymbol behind) =>
            ActionSecurity.Honoured(call.Method).Any(own => own.AttributeClass is { } type
                && IsPermission(type) == IsPermission(behind)
                && (IsPermission(type) || call.Declared.Contains(type.OriginalDefinition)));

        private static bool Replaceable(IMethodSymbol declaration, IMethodSymbol served)
        {
            if (declaration.IsAbstract) return false;
            for (var at = served.OverriddenMethod; at is not null; at = at.OverriddenMethod)
                if (SymbolEqualityComparer.Default.Equals(at.OriginalDefinition, declaration.OriginalDefinition))
                    return true;
            return false;
        }

        private static bool Same(IMethodSymbol method, Use use) => ActionSecurity.Honoured(method).Any(own =>
            SymbolEqualityComparer.Default.Equals(own.AttributeClass, use.Class)
            && own.ConstructorArguments.SequenceEqual(use.Data!.ConstructorArguments)
            && own.NamedArguments.SequenceEqual(use.Data.NamedArguments));

        private void Access(Use use)
        {
            if (use.Place != Place.Method || !Restricts(use.Data!)) return;
            var method = (IMethodSymbol)use.Target;
            if (_served.Of(method).Any(c => !c.Rest)) return;
            var tools = _served.Around(method).Where(r => !r.Call.Rest).ToList();
            if (tools.Count > 0) AccessAround(use, method, tools);
            else if (!ApiGenerator.HasAttr(method, McpToolGenerator.ToolAttribute)) Add(method, use, ToolAccessOnly);
        }

        private void AccessAround(Use use, IMethodSymbol method, IReadOnlyList<ServedIndex.Relation> tools)
        {
            foreach (var relation in tools)
                if (relation.Behind && !Classified(relation.Call.Method)) Add(relation.Call.Method, use, NoOwnAccess);
                else if (!relation.Behind && !Same(relation.Call.Method, use)) Add(method, use, AccessBelow);
        }

        private static bool Restricts(AttributeData access) =>
            McpToolGenerator.ScopeClassName(access) is McpToolGenerator.BoundClass or McpToolGenerator.ResolvedClass;

        private static bool Classified(IMethodSymbol method) =>
            ApiGenerator.HasAttr(method, McpToolGenerator.AccessAttribute);

        private void Identity(Use use)
        {
            if (use.Class.ToDisplayString() != ActionSecurity.AuthorizeAttribute) OnCurrentValue(use);
            else if (use.Target is INamedTypeSymbol type) OnAuthorizedType(type, use);
            else if (use.Target is IMethodSymbol method) OnAuthorizedMethod(method, use);
        }

        private void OnCurrentValue(Use use)
        {
            if (use.Target is not IParameterSymbol parameter) return;
            if (ParameterRoles.Shadowed(parameter, use.Class)) Add(parameter.ContainingSymbol, use, Shadowed);
            if (parameter.ContainingSymbol is IMethodSymbol method
                && (_served.Of(method).Count > 0 || _served.Around(method).Count > 0))
                Missing(method, use, served => !served.Parameters[parameter.Ordinal].GetAttributes()
                    .Any(own => SymbolEqualityComparer.Default.Equals(own.AttributeClass, use.Class)));
            else if (!ParameterRoles.Doubled(parameter))
                Add(parameter.ContainingSymbol, use, scope.IsOwn(parameter) ? CallerValue : CallerRead + Referenced);
        }

        private void Missing(IMethodSymbol method, Use use, Func<IMethodSymbol, bool> lacks)
        {
            var served = _served.Of(method).Count > 0;
            foreach (var relation in _served.Around(method).Where(r => (!served || r.Behind) && lacks(r.Call.Method)))
                Add(relation.Call.Method, use, Uncarried, Remedy(use, method, relation));
        }

        private static string Remedy(Use use, IMethodSymbol declaration, ServedIndex.Relation relation)
        {
            if (!relation.Behind || use.Class.ToDisplayString() != ActionSecurity.AuthorizeAttribute) return "";
            return Replaceable(declaration, relation.Call.Method) ? New : Contract;
        }

        private static bool Authenticated(IMethodSymbol method) => ActionSecurity.Of(method).Authorize;

        private bool HostActs(ISymbol carrier) =>
            scope.IsOwn(carrier) || _served.Of((IMethodSymbol)carrier).All(c => !c.Rest);

        private void Add(ISymbol carrier, Use use, string why, string remedy = "", bool hostActs = false)
        {
            var name = scope.Name(carrier);
            var gate = GateDiagnostics.Display(SymbolNames.MetadataName(use.Class));
            if (_reported.Add((name, gate, why)))
                _found.Add(new Finding(name, gate, Actionable(carrier, why + remedy, hostActs), use.Site));
        }

        private string Actionable(ISymbol carrier, string why, bool hostActs) =>
            hostActs || scope.IsOwn(carrier) || Answers.Any(why.Contains) ? why : why + Reference;
    }
}
