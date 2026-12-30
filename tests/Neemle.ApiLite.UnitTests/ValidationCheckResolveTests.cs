using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckResolveTests
{
    private const string Id = "APILITE044";

    private const string SourcePath = "/proj/Probe.cs";

    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    private static readonly GeneratorCompileHarness.Uncompilable Unresolvable = new(
        "rows write a [Check] the compiler itself refuses",
        "CS0103 The name 'Missing' does not exist",
        "CS0246 The type or namespace name 'NoSuchType' could not be found",
        "CS1729 'CheckAttribute' does not contain a constructor");

    private static CSharpCompilation Build(string declarations, params MetadataReference[] more) =>
        GeneratorCompileHarness.Compile(
            "ValidationCheck_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Usings + declarations, path: SourcePath)],
            [.. GeneratorCompileHarness.PlatformReferences(), .. more], doesNotCompile: Unresolvable);

    private static void AssertCompiles(string declarations, params MetadataReference[] more) =>
        Assert.Empty(Build(declarations, more).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

    private static GeneratorCompileHarness.Outcome Generate(string declarations) =>
        GeneratorCompileHarness.Run(Build(declarations), new ValidationGenerator());

    private static ValidationRule[] Rules(string declarations, string type = "Body")
    {
        var compilation = Build(declarations);
        return [.. compilation.GetTypeByMetadataName("Probe." + type)!.GetMembers().OfType<IPropertySymbol>()
            .SelectMany(p => ValidationRules.Read(p, true, ValidationKinds.All, compilation.Assembly))];
    }

    private static string Body(string member, string method) =>
        $"public sealed class Body {{ {member} public string? V {{ get; set; }} {method} }}";

    private static string At(GeneratorCompileHarness.Outcome outcome, Diagnostic diagnostic) => outcome.Output
        .SyntaxTrees.Single(tree => tree.FilePath == SourcePath).GetText().ToString(diagnostic.Location.SourceSpan);

    private static Diagnostic Refused(string declarations, string reason)
    {
        var run = Generate(declarations);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.StartsWith(
            "The [Check] on 'V' names a method that cannot be resolved for a call. ",
            diagnostic.GetMessage(), Ordinal);
        Assert.Contains(reason, diagnostic.GetMessage(), Ordinal);
        Assert.EndsWith(" The rule is not emitted.", diagnostic.GetMessage(), Ordinal);
        Assert.Empty(Rules(declarations));
        return diagnostic;
    }

    [Theory(DisplayName = "[UC-025] a method of an accepted signature resolves to its holder, name and form, silently")]
    [InlineData("[Check(nameof(M))]", "public static bool M(string? v) => true;", "bool")]
    [InlineData("[Check(nameof(M))]", "public static string? M(string? v) => null;", "text")]
    [InlineData("[Check(\"M\")]", "internal static bool M(string? v) => true;", "bool")]
    [InlineData("[Check(nameof(M))]", "internal static bool M(object? v) => true;", "bool")]
    [InlineData("[Check(nameof(M))]", "public static bool M(IEnumerable<char>? v) => true;", "bool")]
    [InlineData("[Check(nameof(M))]", "public static bool M(IComparable? v) => true;", "bool")]
    [InlineData("[Check(nameof(M))]", "public static bool M(string v) => true;", "bool")]
    public void An_accepted_signature_resolves(string attribute, string method, string form)
    {
        AssertCompiles(Body(attribute, method));
        var declarations = Body(attribute, method);

        var run = Generate(declarations);
        var rule = Assert.Single(Rules(declarations));

        Assert.Empty(run.Diagnostics);
        Assert.Equal(["global::Probe.Body", "M", form], rule.Args);
        Assert.Equal(("check", "check", "{Name} is not valid"), (rule.Kind, rule.Code, rule.Template));
    }

    [Theory(DisplayName = "[UC-025] the parameter takes the member's own type, a base class, an interface, or its "
                          + "nullable")]
    [InlineData("int", "int", true)]
    [InlineData("int", "int?", true)]
    [InlineData("int?", "int?", true)]
    [InlineData("int?", "object", true)]
    [InlineData("int?", "ValueType", true)]
    [InlineData("int?", "IComparable<int>", true)]
    [InlineData("Child", "Parent", true)]
    [InlineData("Child", "IKind", true)]
    [InlineData("int[]", "IEnumerable<int>", true)]
    [InlineData("List<string>", "IList<string>", true)]
    [InlineData("DayOfWeek", "Enum", true)]
    [InlineData("string", "int", false)]
    [InlineData("int?", "int", false)]
    [InlineData("int", "long", false)]
    [InlineData("Parent", "Child", false)]
    [InlineData("List<string>", "List<int>", false)]
    public void The_parameter_accepts_the_value_or_the_rule_is_refused(string member, string parameter, bool accepted)
    {
        var declarations =
            "public interface IKind { } public class Parent : IKind { } public class Child : Parent { }\n"
            + $"public sealed class Body {{ [Check(nameof(M))] public {member} V {{ get; set; }} = default!; "
            + $"public static bool M({parameter} v) => true; }}";

        var run = Generate(declarations);

        Assert.Equal(accepted, run.Diagnostics.IsEmpty);
        Assert.Equal(accepted ? 1 : 0, Rules(declarations).Length);
        if (!accepted) Assert.Equal(Id, Assert.Single(run.Diagnostics).Id);
    }

    [Fact(DisplayName = "[UC-025] the registry row: strict, any type, default text, code check, no schema keyword")]
    public void The_registry_row()
    {
        var row = ValidationKinds.Check;

        Assert.Contains(row, ValidationKinds.All);
        Assert.Equal(
            ("Neemle.ApiLite.Validation.CheckAttribute", "check", "check", "{Name} is not valid", true),
            (row.MetadataName, row.Kind, row.Code, row.Template, row.Strict));
        Assert.Null(row.SchemaKeyword);
        Assert.Null(row.ExclusiveSchemaKeyword);
        Assert.True(row.Accepts(null!));
        Assert.Equal(TemplatePlaceholder.Name | TemplatePlaceholder.Field, row.Allowed);
    }

    [Fact(DisplayName = "[UC-025] the attribute allows several on one member, and names ErrorMessage and Code")]
    public void The_attribute_shape()
    {
        var type = typeof(Neemle.ApiLite.Validation.CheckAttribute);
        var usage = (AttributeUsageAttribute)Attribute.GetCustomAttribute(type, typeof(AttributeUsageAttribute))!;

        Assert.True(usage.AllowMultiple);
        Assert.NotNull(type.GetConstructor([typeof(string)]));
        Assert.NotNull(type.GetConstructor([typeof(Type), typeof(string)]));
        Assert.NotNull(type.GetProperty("ErrorMessage"));
        Assert.NotNull(type.GetProperty("Code"));
        Assert.Equal(
            "Neemle.ApiLite.Validation.CheckAttribute",
            ValidationKinds.Check.MetadataName);
    }

    [Fact(DisplayName = "[UC-025] a string argument and a holder given as a type resolve alike")]
    public void A_holder_given_as_a_type_resolves()
    {
        const string declarations = "public static class Rules { public static bool Ok(string? v) => true; }\n"
            + "public sealed class Body { [Check(typeof(Rules), nameof(Rules.Ok))] public string? V { get; set; } }";

        AssertCompiles(declarations);

        var run = Generate(declarations);

        Assert.Empty(run.Diagnostics);
        Assert.Equal(["global::Probe.Rules", "Ok", "bool"], Assert.Single(Rules(declarations)).Args);
    }

    [Fact(DisplayName = "[UC-025] a static method of a base class is found on the holder, and a hiding one is not a "
                        + "second")]
    public void A_base_class_method_is_found()
    {
        const string declarations = "public class Shared { public static bool Ok(string? v) => true; "
            + "public static bool Hid(string? v) => true; }\n"
            + "public class Rules : Shared { public new static bool Hid(string? v) => false; }\n"
            + "public sealed class Body { [Check(typeof(Rules), nameof(Shared.Ok)), Check(typeof(Rules), \"Hid\")] "
            + "public string? V { get; set; } }";

        AssertCompiles(declarations);

        Assert.Empty(Generate(declarations).Diagnostics);
        Assert.Equal(2, Rules(declarations).Length);
    }

    [Fact(DisplayName = "[UC-025] a Check on a record positional property resolves a method of the record")]
    public void A_record_positional_property_resolves()
    {
        const string declarations = "public sealed record Body([property: Check(\"Ok\")] string V)\n"
            + "{ public static bool Ok(string v) => true; }";

        AssertCompiles(declarations);

        Assert.Empty(Generate(declarations).Diagnostics);
        Assert.Equal(["global::Probe.Body", "Ok", "bool"], Assert.Single(Rules(declarations)).Args);
    }

    [Fact(DisplayName = "[UC-025] ErrorMessage and Code are allowed with the bool form, Code with the string form")]
    public void The_message_belongs_to_the_bool_form()
    {
        const string declarations = "public sealed class Body {"
            + " [Check(nameof(Yes), ErrorMessage = \"{Name} is bad\", Code = \"x\")] public string? V { get; set; }"
            + " [Check(nameof(Text), Code = \"y\")] public string? W { get; set; }"
            + " public static bool Yes(string? v) => true; public static string? Text(string? v) => null; }";

        AssertCompiles(declarations);

        var run = Generate(declarations);
        var rules = Rules(declarations);

        Assert.Empty(run.Diagnostics);
        Assert.Equal(
            [("{Name} is bad", "x", "bool"), ("{Name} is not valid", "y", "text")],
            rules.Select(rule => (rule.Template, rule.Code, rule.Args[2])));
    }

    [Theory(DisplayName = "[UC-025] [SEC][UC-028] a method that cannot be used is one error at the attribute, and no "
                          + "rule")]
    [InlineData("[Check(nameof(Missing))]", "", "no method named 'Missing' is declared on 'Body'")]
    [InlineData("[Check(\"\")]", "", "the method name is empty")]
    [InlineData("[Check(\"  \")]", "", "the method name is empty")]
    [InlineData("[Check(nameof(M))]", "public bool M(string? v) => true;", "'M' is an instance method")]
    [InlineData("[Check(nameof(M))]", "public static bool M(string? v) => true; public static bool M(int v) => true;",
        "'M' names 2 methods")]
    [InlineData("[Check(nameof(M))]", "public static bool M(string? v) => true; public bool M(int v) => true;",
        "'M' names 2 methods")]
    [InlineData(
        "[Check(nameof(M))]",
        "public static bool M(string? v) => true; public static bool M(string? v, int w) => true;",
        "'M' names 2 methods")]
    [InlineData(
        "[Check(\"op_Implicit\")]", "public static implicit operator int(Body body) => 0;",
        "no method named 'op_Implicit' is declared on 'Body'")]
    [InlineData("[Check(\"a\", \"b\", \"c\")]", "", "the attribute is not written with a method name")]
    [InlineData(
        "[Check(nameof(M))]", "private static bool M(string? v) => true;", "is not accessible from the generated code")]
    [InlineData("[Check(nameof(M))]", "protected static bool M(string? v) => true;", "it is protected")]
    [InlineData("[Check(nameof(M))]", "public static int M(string? v) => 1;", "is declared as 'int M(string?)'")]
    [InlineData("[Check(nameof(M))]", "public static void M(string? v) { }", "is declared as 'void M(string?)'")]
    [InlineData("[Check(nameof(M))]", "public static bool M() => true;", "is declared as 'bool M()'")]
    [InlineData("[Check(nameof(M))]", "public static bool M(string? v, int w) => true;", "is declared as 'bool M(")]
    [InlineData("[Check(nameof(M))]", "public static bool M<T>(T v) => true;", "is declared as 'bool M<>(")]
    [InlineData("[Check(nameof(M))]", "public static bool M(ref string? v) => true;", "is declared as 'bool M(")]
    [InlineData("[Check(nameof(M))]", "public static bool M(in string? v) => true;", "is declared as 'bool M(")]
    [InlineData("[Check(nameof(M))]", "public static ref bool M(string? v) { throw null!; }", "is declared as")]
    [InlineData("[Check(nameof(M))]", "private protected static bool M(string? v) => true;", "it is private protected")]
    [InlineData("[Check(nameof(M))]", "[Obsolete(\"x\", true)] public static bool M(string? v) => true;",
        "obsolete as an error")]
    [InlineData("[Check]", "", "the attribute is not written with a method name")]
    [InlineData("[Check(typeof(NoSuchType), \"Ok\")]", "", "is not a class, a struct or an interface")]
    [InlineData(
        "[Check(nameof(M))]", "public static bool M(int v) => true;",
        "which does not accept a value of type 'string?'")]
    [InlineData("[Check(nameof(M), ErrorMessage = \"no\")]", "public static string? M(string? v) => null;",
        "ErrorMessage is set, but 'M' returns the text itself")]
    public void A_method_that_cannot_be_used_is_refused(string attribute, string method, string reason)
    {
        var declarations = Body(attribute, method);

        var diagnostic = Refused(declarations, reason);

        Assert.StartsWith("Check", At(Generate(declarations), diagnostic), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a method that is not found says that a method of another source generator is not "
                        + "visible")]
    public void A_missing_method_names_the_peer_limit()
    {
        var diagnostic = Refused(Body("[Check(nameof(Missing))]", ""), "must be declared in source");

        Assert.Contains(
            "written by another source generator is not visible to this one", diagnostic.GetMessage(), Ordinal);
    }
}
