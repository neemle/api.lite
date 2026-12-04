using System.Collections;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (increment 2, round C1): a model a read stage returns is compared with the one it returned last time, to
// decide whether the stages after it run again. A field that compares by reference (an ImmutableArray, a List, an
// array, a Dictionary, an interface-typed collection, a class that is no record) makes every read unequal to the
// last one, and Collect, the emission and every later stage rerun on every edit. The roots are walked by type.
[Trait("Layer", "Unit")]
public sealed class ModelEqualityTests
{
    private static Type Nested(Type owner, string name) =>
        owner.GetNestedType(name, BindingFlags.NonPublic | BindingFlags.Public)
        ?? throw new InvalidOperationException($"{owner.Name}.{name} is not declared");

    public static IEnumerable<object[]> Roots() =>
    [
        [typeof(ApiGenerator.ControllerRead)],
        [Nested(typeof(OpenApiGenerator), "ControllerDoc")],
        [typeof(RegistrationGenerator.Seam)],
        [Nested(typeof(ValidationGenerator), "ValidatedType")],
        [typeof(ApiGenerator.ApiParamProblem)],
    ];

    [Theory(DisplayName = "no member of the model compares by reference")]
    [MemberData(nameof(Roots))]
    public void A_model_compares_structurally(Type root)
    {
        var problems = new List<string>();
        Walk(root, root.Name, new HashSet<Type>(), problems);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
    }

    [Fact(DisplayName = "the walk finds a reference-compared member")]
    public void The_walk_is_not_blind()
    {
        var problems = new List<string>();
        Walk(typeof(Bad), nameof(Bad), new HashSet<Type>(), problems);
        Assert.Equal(5, problems.Count);
    }

    private sealed record Bad(
        System.Collections.Immutable.ImmutableArray<string> A, List<string> B, string[] C, Dictionary<string, string> D,
        IReadOnlyList<string> E);

    private static void Walk(Type type, string path, HashSet<Type> seen, List<string> problems)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(Location))
            return;
        if (ComparesByReference(type))
        {
            problems.Add($"{path}: {type.Name} compares by reference");
            return;
        }
        if (IsStructural(type))
        {
            foreach (var argument in type.GetGenericArguments()) Walk(argument, path + "<>", seen, problems);
            return;
        }
        if (!seen.Add(type)) return;
        if (IsCompilationObject(type))
        {
            problems.Add($"{path}: {type.Name} is a compilation object");
            return;
        }
        if (type.GetMethod("<Clone>$") is null)
        {
            problems.Add($"{path}: {type.Name} is not a record, so it compares by reference");
            return;
        }
        foreach (var property in RecordProperties(type))
            Walk(property.PropertyType, $"{path}.{property.Name}", seen, problems);
    }

    private static bool ComparesByReference(Type type) =>
        type.IsArray || type.IsInterface || type.Namespace == "System.Collections.Generic"
        || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(System.Collections.Immutable.ImmutableArray<>));

    // An EquatableArray and a value tuple compare by their elements: the walk goes on into the element types.
    private static bool IsStructural(Type type) =>
        type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(EquatableArray<>)
            || type.FullName!.StartsWith("System.ValueTuple", StringComparison.Ordinal));

    private static bool IsCompilationObject(Type type) =>
        typeof(ISymbol).IsAssignableFrom(type) || typeof(SemanticModel).IsAssignableFrom(type)
        || typeof(Compilation).IsAssignableFrom(type) || typeof(SyntaxNode).IsAssignableFrom(type);

    // The positional and declared properties of a record: the ones a compiler-made backing field stores.
    private static IEnumerable<PropertyInfo> RecordProperties(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(p => p.GetIndexParameters().Length == 0 && p.Name != "EqualityContract"
                && p.GetMethod is { } getter && !getter.IsStatic)
            .Where(p => type.GetField($"<{p.Name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic) is not null);
}
