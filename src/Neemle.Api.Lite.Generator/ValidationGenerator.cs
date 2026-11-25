using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Neemle.Api.Lite.Generator;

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
        if (t is null) return null;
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
                var num = a.ConstructorArguments.Length > 0 && a.ConstructorArguments[0].Value is int v ? v : 0;
                switch (a.AttributeClass?.ToDisplayString())
                {
                    case "Neemle.Api.Lite.Validation.RequiredAttribute":
                        if (isString) rules.Add(new Rule(p.Name, "required", 0));
                        else if (isNullableValue) rules.Add(new Rule(p.Name, "required-nullable", 0));
                        else if (isValue) rules.Add(new Rule(p.Name, "required-value", 0));
                        break;
                    case "Neemle.Api.Lite.Validation.EmailAttribute": if (isString) rules.Add(new Rule(p.Name, "email", 0)); break;
                    case "Neemle.Api.Lite.Validation.MinLengthAttribute": if (isString) rules.Add(new Rule(p.Name, "min", num)); break;
                    case "Neemle.Api.Lite.Validation.MaxLengthAttribute": if (isString) rules.Add(new Rule(p.Name, "max", num)); break;
                }
            }
        }
        return rules.Count == 0 ? null : new ValidatedType(t.ToDisplayString(), rules.ToImmutableArray());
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
