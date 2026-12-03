using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.ApiLite.Generator;

[Generator]
public sealed class ValidationGenerator : IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var types = context.SyntaxProvider.CreateSyntaxProvider(
                static (n, _) => n is TypeDeclarationSyntax,
                static (ctx, _) => Read(ctx.SemanticModel.GetDeclaredSymbol(ctx.Node) as INamedTypeSymbol))
            .Where(static x => x is not null)
            .Collect();

        context.RegisterSourceOutput(types, static (spc, models) => Emit(spc, models));
    }

    private static ValidatedType? Read(INamedTypeSymbol? t)
    {
        if (t is null || !Emittable(t)) return null;
        var rules = RuleSet(t);
        return rules.Count == 0 ? null : new ValidatedType(t.ToDisplayString(), rules.ToImmutableArray());
    }

    // An overload is written only for a type declared in this compilation's source (GeneratedValidation is internal, so
    // a referenced assembly's overloads are not visible here) and only for a type no generic type encloses: a closed
    // Payload<Guid> still names the open Payload<T> declaration, and a non-generic Validate parameter cannot name an
    // open type parameter.
    private static bool Emittable(INamedTypeSymbol t)
    {
        if (!t.Locations.Any(l => l.IsInSource)) return false;
        for (var x = t; x is not null; x = x.ContainingType)
            if (x.IsGenericType) return false;
        return true;
    }

    // A validator overload is written for the type exactly when Read returns a model, and the REST endpoint calls it
    // exactly when this says so: one predicate, so a body's call and its overload cannot disagree.
    internal static bool HasValidator(INamedTypeSymbol type) => Read(type) is not null;

    private static List<Rule> RuleSet(INamedTypeSymbol t)
    {
        var rules = new List<Rule>();
        foreach (var p in t.GetMembers().OfType<IPropertySymbol>())
        {
            var isString = p.Type.SpecialType == SpecialType.System_String;
            var inner = p.Type is INamedTypeSymbol { IsGenericType: true } n
                && n.ConstructedFrom.SpecialType == SpecialType.System_Nullable_T ? n.TypeArguments[0] : null;
            var isNullableValue = inner is not null && DefaultIsAbsent(inner);
            var isValue = inner is null && DefaultIsAbsent(p.Type);

            foreach (var a in p.GetAttributes())
            {
                // Value of an array-kind constant throws, and a body type from a referenced assembly carries such attributes
                // (MemberNotNull and the like), so only a primitive first argument is read.
                var num = a.ConstructorArguments.Length > 0 && a.ConstructorArguments[0] is { Kind: TypedConstantKind.Primitive, Value: int v } ? v : 0;
                switch (a.AttributeClass?.ToDisplayString())
                {
                    case "Neemle.ApiLite.Validation.RequiredAttribute":
                        if (isString) rules.Add(new Rule(p.Name, "required", 0));
                        else if (isNullableValue) rules.Add(new Rule(p.Name, "required-nullable", 0));
                        else if (isValue) rules.Add(new Rule(p.Name, "required-value", 0));
                        break;
                    case "Neemle.ApiLite.Validation.EmailAttribute": if (isString) rules.Add(new Rule(p.Name, "email", 0)); break;
                    case "Neemle.ApiLite.Validation.MinLengthAttribute": if (isString) rules.Add(new Rule(p.Name, "min", num)); break;
                    case "Neemle.ApiLite.Validation.MaxLengthAttribute": if (isString) rules.Add(new Rule(p.Name, "max", num)); break;
                }
            }
        }
        return rules;
    }

    private static bool DefaultIsAbsent(ITypeSymbol t)
    {
        if (t.TypeKind == TypeKind.Enum) return false;
        if (t.ToDisplayString() is "System.Guid" or "System.DateTime" or "System.DateTimeOffset") return true;
        return t.SpecialType is SpecialType.System_Int16 or SpecialType.System_Int32 or SpecialType.System_Int64
            or SpecialType.System_UInt16 or SpecialType.System_UInt32 or SpecialType.System_UInt64
            or SpecialType.System_Byte or SpecialType.System_SByte
            or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_Decimal;
    }

    private static void Emit(SourceProductionContext spc, ImmutableArray<ValidatedType?> models)
    {
        var distinct = models.Where(m => m is not null).Select(m => m!)
            .GroupBy(m => m.TypeFull).Select(g => g.First()).ToArray();
        if (distinct.Length == 0) return;

        var code = ValidationEmit.Render(
            distinct.Select(m => (m.TypeFull, m.Rules.Select(r => (r.Prop, r.Kind, r.N)).ToArray())).ToArray());
        spc.AddSource("ApiLite.Validators.g.cs", code);
    }

    private sealed record ValidatedType(string TypeFull, ImmutableArray<Rule> Rules);
    private sealed record Rule(string Prop, string Kind, int N);
}
