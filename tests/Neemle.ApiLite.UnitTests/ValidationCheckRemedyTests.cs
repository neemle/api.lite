using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckRemedyTests
{
    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    private const string Remote = "using Neemle.ApiLite.Validation;\nnamespace Lib;\n"
        + "public static class Rules { public static bool Open(string? v) => true; "
        + "public static bool Wrong(int v) => true; internal static bool Closed(string? v) => true; }\n"
        + "public interface IGen<T> { static bool Ok(string? v) => true; }\n"
        + "public class RemoteBase {\n"
        + " [Check(nameof(IntOnly))] public string? A { get; set; }\n"
        + " [Check(\"Typo\")] public string? B { get; set; }\n"
        + " [Check(nameof(Wrong))] public string? C { get; set; }\n"
        + " [Check(typeof(IGen<int>), \"Ok\")] public string? D { get; set; }\n"
        + " internal static bool IntOnly(string? v) => true; public static bool Wrong(int v) => true; }";

    private static MetadataReference Image(string source)
    {
        var library = GeneratorCompileHarness.Compile(
            "RemedyImage_" + Guid.NewGuid().ToString("N"), source, GeneratorCompileHarness.PlatformReferences(),
            uniqueName: false);
        return GeneratorCompileHarness.ImageReference(library);
    }

    private static string[] Run(string declarations, params MetadataReference[] more)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "RemedyProbe_" + Guid.NewGuid().ToString("N"), Usings + declarations,
            [.. GeneratorCompileHarness.PlatformReferences(), .. more],
            doesNotCompile: new GeneratorCompileHarness.Uncompilable(
                "one row hides the method in a type that is obsolete as an error", "CS0619 'Old' is obsolete"));
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        Assert.All(run.Diagnostics, d => Assert.Equal("APILITE044", d.Id));
        return [.. run.Diagnostics.Select(d => d.GetMessage()).Order(StringComparer.Ordinal)];
    }

    private static string Only(string declarations, params MetadataReference[] more) =>
        Assert.Single(Run(declarations, more));

    [Theory(DisplayName = "[UC-025] a malformed qualified name asks for a dot-free identifier, not for a typeof")]
    [InlineData(".")]
    [InlineData("A.")]
    [InlineData(".Ok")]
    [InlineData("A..B")]
    public void A_malformed_name_gets_a_dot_free_remedy(string name)
    {
        var message = Only($"public sealed class Body {{ [Check(\"{name}\")] public string? V {{ get; set; }} }}");

        Assert.Contains("Name the method with a dot-free identifier, as nameof(Method)", message, Ordinal);
        Assert.DoesNotContain("typeof(", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a verbatim identifier is the name of the method without its @")]
    public void A_verbatim_name_is_taken_without_the_at()
    {
        const string declarations = "public sealed class Body { [Check(\"@class\")] public string? V { get; set; } "
            + "public static bool @class(string? v) => true; }";

        Assert.Empty(Run(declarations));
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a Check of a referenced base is not told to declare a method in "
                        + "source")]
    public void A_referenced_base_is_told_where_the_fix_is()
    {
        var messages = Run("public sealed class Heir : Lib.RemoteBase { }", Image(Remote));

        Assert.Equal(4, messages.Length);
        Assert.All(messages, m => Assert.Contains("written in the referenced assembly 'RemedyImage_", m, Ordinal));
        Assert.All(messages, m => Assert.DoesNotContain("in source on a type of this assembly", m, Ordinal));
        Assert.Single(messages, m => m.Contains("'IntOnly' is visible", Ordinal));
        Assert.Single(messages, m => m.Contains("'Typo' is visible", Ordinal)
            && m.Contains("fix the name there if it is a typo", Ordinal));
        Assert.Single(messages, m => m.Contains("the parameter of 'Wrong' is 'int'", Ordinal));
        Assert.Single(messages, m => m.Contains("is a generic type, or nested in one", Ordinal));
        Assert.All(
            messages.Where(m => m.Contains("not public", Ordinal)),
            m => Assert.Contains("grant InternalsVisibleTo to this one", m, Ordinal));
    }

    [Fact(DisplayName = "[UC-025] the same referenced base resolves where its assembly grants InternalsVisibleTo")]
    public void A_granting_assembly_makes_the_same_code_resolve()
    {
        const string source = "using Neemle.ApiLite.Validation;\n"
            + "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"RemedyHeir\")]\nnamespace Lib;\n"
            + "public class Granting {\n"
            + " [Check(nameof(IntOnly))] public string? A { get; set; }\n"
            + " internal static bool IntOnly(string? v) => true; }";
        var compilation = GeneratorCompileHarness.Compile(
            "RemedyHeir", Usings + "public sealed class Heir : Lib.Granting { }",
            [.. GeneratorCompileHarness.PlatformReferences(), Image(source)], uniqueName: false);

        Assert.Empty(GeneratorCompileHarness.Run(compilation, new ValidationGenerator()).Diagnostics);
    }

    [Fact(DisplayName = "[UC-025] a typo on a public referenced holder says the method is not there, with the working "
                        + "fixes")]
    public void A_typo_on_a_public_referenced_holder_is_not_told_to_make_it_public_alone()
    {
        var message = Only(
            "public sealed class Body { [Check(typeof(Lib.Rules), \"Typo\")] public string? V { get; set; } }",
            Image(Remote));

        Assert.Contains("the method is not there, or it is not public", message, Ordinal);
        Assert.Contains("Fix the name if it is a typo", message, Ordinal);
        Assert.Contains("make it public in 'RemedyImage_", message, Ordinal);
        Assert.Contains(
            "declare 'static bool M(T)' or 'static string? M(T)' named 'Typo' in source on a type", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a method of a referenced holder in the wrong form is not told to be changed in "
                        + "place")]
    public void A_wrong_method_of_a_referenced_holder_is_replaced_in_source()
    {
        var message = Only(
            "public sealed class Body { [Check(typeof(Lib.Rules), \"Wrong\")] public string? V { get; set; } }",
            Image(Remote));

        Assert.Contains("The method is in the referenced assembly 'RemedyImage_", message, Ordinal);
        Assert.Contains("name it with Check(typeof(YourType), nameof(YourType.Method))", message, Ordinal);
        Assert.DoesNotContain("Change it to", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] an inaccessible method of a source reference says to grant access or make it public")]
    public void An_internal_method_of_another_assembly_names_the_access_fixes()
    {
        var reference = GeneratorCompileHarness.Compile(
            "RemedySource_" + Guid.NewGuid().ToString("N"),
            "namespace Lib;\npublic static class Rules { internal static bool Closed(string? v) => true; }",
            GeneratorCompileHarness.PlatformReferences(), uniqueName: false).ToMetadataReference();

        var message = Only(
            "public sealed class Body { [Check(typeof(Lib.Rules), \"Closed\")] public string? V { get; set; } }",
            reference);

        Assert.Contains(
            "'Closed' is not accessible from the generated code (it is internal to another assembly)",
            message, Ordinal);
        Assert.Contains(
            "grant InternalsVisibleTo to this one, or make it public there",
            message, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] the remedies of the methods of this assembly say what the owner can do here")]
    [InlineData("private static bool M(string? v) => true;", "Make it public or internal")]
    [InlineData(
        "[Obsolete(\"x\", true)] public static bool M(string? v) => true;", "Take the error flag off its [Obsolete]")]
    [InlineData("public bool M(string? v) => true;", "Make it static")]
    public void The_remedies_of_an_own_method_edit_the_method(string method, string remedy)
    {
        var message = Only(
            $"public sealed class Body {{ [Check(nameof(M))] public string? V {{ get; set; }} {method} }}");

        Assert.Contains(remedy, message, Ordinal);
        Assert.DoesNotContain("referenced assembly", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a method in a type that cannot be named says to move it")]
    public void A_method_in_a_hidden_type_says_to_move_it()
    {
        const string declarations =
            "[Obsolete(\"x\", true)] public class Old { public static bool Ok(string? v) => true; }\n"
            + "public class Rules : Old { }\n"
            + "public sealed class Body { [Check(typeof(Rules), \"Ok\")] public string? V { get; set; } }";

        var message = Only(declarations);

        Assert.Contains("it is in a type that cannot be named", message, Ordinal);
        Assert.Contains("Move it to a type that is not private, protected or file-local", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a method generic in its holder is moved out of it, in the interface and the class "
                        + "alike")]
    public void A_generic_holder_is_moved_out_of()
    {
        const string declarations = "public interface IGen<T> { static bool Ok(string? v) => true; }\n"
            + "public sealed class Body { [Check(typeof(IGen<int>), \"Ok\")] public string? V { get; set; } }";

        Assert.Contains("Check(typeof(Holder), nameof(Method))", Only(declarations), Ordinal);
    }
}
