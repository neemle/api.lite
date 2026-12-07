using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P5: the mutants no test can kill, and why. McpToolGenerator holds four guards that the framework's own
// metadata makes redundant today; deleting any one of them changes no answer for any declaration the compiler lets
// through, so a test that fails on the deleted guard cannot exist. They stay as defensive statements of intent, and
// these tests state the premise each one rests on, so that a framework change that makes a guard necessary turns a
// test red here and not a declaration wrong in the field:
//
//   1. ShapeSetElement: `element.SpecialType == System_String` -> null
//   2. ShapeSetElement: `element.ToDisplayString() == "System.Guid"` -> null
//      Both are already answered by the last line (`Positional(element).Length > 0`): no public constructor of string
//      or Guid has every parameter named after a property of its type (string has Length and an indexer, Guid has
//      no instance property).
//   3. ScopeClassName: `f.HasConstantValue &&`
//   4. ScopeClassName: the `Value: { }` arm of the pattern (a null constructor argument, a null object) next to it.
//      The type of a constructor argument of an attribute is a primitive, string, object, Type, an enum or an array
//      of one of those (an array fails the `Type: INamedTypeSymbol` arm, which is asked before the value, so its
//      .Value, which throws for an array, is never read). For such a type a field has a constant value exactly when
//      its ConstantValue is not null, so `Equals(f.ConstantValue, value)` is false for a field with no constant when
//      value is not null (guard 3 redundant) and for every field when value is null (guard 4 redundant).
[Trait("Layer", "Unit")]
public sealed class McpToolRedundantGuardTests
{
    private const string Source = """
        namespace Probe;
        public enum Own { First = 1, Second = 2 }
        """;

    private static readonly Lazy<Microsoft.CodeAnalysis.CSharp.CSharpCompilation> Compilation = new(() =>
    {
        var compilation = GeneratorCompileHarness.Compile(
            "McpRedundantGuards", Source, GeneratorCompileHarness.FrameworkReferences());
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation;
    });

    private static INamedTypeSymbol Type(string metadataName) =>
        Compilation.Value.GetTypeByMetadataName(metadataName)
        ?? throw new InvalidOperationException(metadataName + " is not in the compilation");

    [Theory(DisplayName = "no constructor of a string or a Guid names properties of its own type, so the two early "
                          + "returns of ShapeSetElement are answered by its last line too")]
    [InlineData("System.String")]
    [InlineData("System.Guid")]
    public void A_string_and_a_guid_have_no_positional_members(string metadataName)
    {
        var type = Type(metadataName);

        Assert.Empty(McpToolGenerator.Positional(type));
        Assert.Contains(type.InstanceConstructors, c => c.DeclaredAccessibility == Accessibility.Public
            && c.Parameters.Length > 0);
    }

    [Theory(DisplayName = "a field of a type an attribute argument can have holds a constant exactly when its constant "
                          + "is not null, so ScopeClassName's HasConstantValue and null-value guards are redundant")]
    [InlineData("System.String")]
    [InlineData("System.Object")]
    [InlineData("System.Type")]
    [InlineData("System.Boolean")]
    [InlineData("System.Char")]
    [InlineData("System.Int32")]
    [InlineData("System.Int64")]
    [InlineData("System.Double")]
    [InlineData("System.DayOfWeek")]
    [InlineData("Probe.Own")]
    public void A_field_has_a_constant_exactly_when_the_constant_is_not_null(string metadataName)
    {
        var fields = Type(metadataName).GetMembers().OfType<IFieldSymbol>().ToList();

        Assert.All(fields, f => Assert.Equal(f.HasConstantValue, f.ConstantValue is not null));
    }

    [Fact(DisplayName = "the premise is not vacuous: the enums hold constants and the metadata enum holds a field "
                        + "without one")]
    public void The_premise_is_checked_on_fields_of_both_kinds()
    {
        Assert.Equal(new[] { "First", "Second" },
            Type("Probe.Own").GetMembers().OfType<IFieldSymbol>().Where(f => f.HasConstantValue)
                .Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Contains(Type("System.String").GetMembers().OfType<IFieldSymbol>(), f => !f.HasConstantValue);
    }
}
