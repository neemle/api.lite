using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckAdvicePointsTests
{
    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    private const string Elsewhere = "written in the referenced assembly 'PointsLib_";

    private static string Library()
    {
        var text = new StringBuilder("using System;\nusing Neemle.ApiLite.Validation;\nnamespace Lib;\n"
            + "public class Shared<T> { public static bool Ok(string? v) => true; }\n"
            + "public class RemoteGenBase : Shared<int> { }\n"
            + "public class Outer<T> { public static class Inner { public static bool Ok(string? v) => true; } }\n"
            + "public class Holders { public static string? TextOwn(string? v) => null; "
            + "public static bool Param(int v) => true; "
            + "public static ref readonly bool RR(string? v) { throw null!; } }\n"
            + "internal class HiddenOuter { public class Inner { public static bool Ok(string? v) => true; } }\n"
            + "public class Deep0 { public static bool Deep(string? v) => true; }\n");
        for (var i = 1; i < 300; i++) text.Append($"public class Deep{i} : Deep{i - 1} {{ }}\n");
        text.Append("public class RemoteAttrs {\n"
            + " [Check(typeof(RemoteGenBase), \"Ok\")] public string? G { get; set; }\n"
            + " [Check(\"Holders.TextOwn\")] public string? Q { get; set; }\n"
            + " [Check(\".\")] public string? M { get; set; }\n"
            + " [Check(typeof(Holders), \"TextOwn\", ErrorMessage = \"x\")] public string? E { get; set; }\n"
            + " [Check(typeof(Deep299), \"Nope\")] public string? D { get; set; }\n"
            + " [Check(typeof(Outer<int>.Inner), \"Ok\")] public string? N { get; set; }\n"
            + " [Check(typeof(HiddenOuter.Inner), \"Ok\")] public string? H { get; set; }\n"
            + " [Check(typeof(DayOfWeek), \"Ok\")] public string? K { get; set; } }\n");
        return text.ToString();
    }

    private static MetadataReference Image()
    {
        var library = GeneratorCompileHarness.Compile(
            "PointsLib_" + Guid.NewGuid().ToString("N"), Library(), GeneratorCompileHarness.PlatformReferences(),
            uniqueName: false);
        using var stream = new MemoryStream();
        Assert.True(library.Emit(stream).Success);
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static string[] Run(string declarations, bool referenced)
    {
        MetadataReference[] extra = referenced ? [Image()] : [];
        var compilation = GeneratorCompileHarness.Compile(
            "PointsMain_" + Guid.NewGuid().ToString("N"), Usings + declarations,
            [.. GeneratorCompileHarness.PlatformReferences(), .. extra]);
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        Assert.All(run.Diagnostics, d => Assert.Equal("APILITE044", d.Id));
        return [.. run.Diagnostics.Select(d => d.GetMessage())];
    }

    private static string Only(string declarations, bool referenced = true) =>
        Assert.Single(Run(declarations, referenced));

    private static string Body(string attribute) =>
        $"public sealed class Body {{ {attribute} public string? V {{ get; set; }} }}";

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] every fault of an attribute written in a referenced base is fixed "
                        + "there")]
    public void Every_fault_of_a_referenced_base_is_fixed_in_that_assembly()
    {
        var messages = Run("public sealed class Heir : Lib.RemoteAttrs { }", referenced: true);

        Assert.Equal(8, messages.Length);
        Assert.All(
            messages.Where(m => !m.Contains("internal to another assembly", Ordinal)),
            m => Assert.Contains(Elsewhere, m, Ordinal));
        Assert.All(
            messages.Where(m => !m.Contains("internal to another assembly", Ordinal)),
            m => Assert.Contains(", so it can only be fixed there", m, Ordinal));
        Assert.Single(messages, m => m.Contains("is declared in the generic type 'Shared<int>'", Ordinal));
        Assert.Equal(2, messages.Count(m => m.Contains("a method name holds no '.'", Ordinal)));
        Assert.Single(
            messages, m => m.Contains("ErrorMessage is set, but 'TextOwn' returns the text itself", Ordinal));
        Assert.Single(messages, m => m.Contains("deeper than that limit", Ordinal));
        Assert.Single(messages, m => m.Contains("is a generic type, or nested in one", Ordinal));
        Assert.Single(
            messages,
            m => m.Contains("it is internal to another assembly", Ordinal)
                 && m.Contains("Have the assembly 'PointsLib_", Ordinal));
        Assert.Single(messages, m => m.Contains("'DayOfWeek' is not a class, a struct or an interface", Ordinal));
        Assert.All(messages, m => Assert.DoesNotContain("declare a method of that form in source", m, Ordinal));
        Assert.All(messages, m => Assert.DoesNotContain("Make it public", m, Ordinal));
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] the method of a generic base of a referenced holder is replaced in "
                        + "source")]
    public void A_method_of_a_generic_base_of_a_referenced_holder_is_replaced_in_source()
    {
        var message = Only(Body("[Check(typeof(Lib.RemoteGenBase), \"Ok\")]"));

        Assert.Contains("'Ok' is declared in the generic type 'Shared<int>'", message, Ordinal);
        Assert.Contains("The method is in the referenced assembly 'PointsLib_", message, Ordinal);
        Assert.Contains("name it with Check(typeof(YourType), nameof(YourType.Method))", message, Ordinal);
        Assert.DoesNotContain("in a type that is not generic", message, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [SEC][UC-028] a wrong parameter or a ref readonly return of a referenced holder is "
                          + "replaced in source")]
    [InlineData("Param", "which does not accept a value of type 'string?'")]
    [InlineData("RR", "'RR' is declared as '")]
    public void A_wrong_shape_of_a_referenced_holder_is_replaced_in_source(string method, string why)
    {
        var message = Only(Body($"[Check(typeof(Lib.Holders), \"{method}\")]"));

        Assert.Contains(why, message, Ordinal);
        Assert.Contains("The method is in the referenced assembly 'PointsLib_", message, Ordinal);
        Assert.DoesNotContain("Change it to", message, Ordinal);
        Assert.DoesNotContain("Declare the parameter as", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a type nested in a generic one is a generic holder")]
    public void A_type_nested_in_a_generic_one_is_a_generic_holder()
    {
        const string declarations = "public class Outer<T> { public static class Inner "
            + "{ public static bool Ok(string? v) => true; } }\n"
            + "public sealed class Body { [Check(typeof(Outer<int>.Inner), \"Ok\")] public string? V { get; set; } }";

        Assert.Contains("is a generic type, or nested in one", Only(declarations, referenced: false), Ordinal);
    }

    [Theory(DisplayName = "[UC-025] the reason of an inaccessible method of this assembly names its accessibility")]
    [InlineData("private", "(it is private)")]
    [InlineData("protected", "(it is protected)")]
    [InlineData("private protected", "(it is private protected)")]
    public void The_reason_names_the_accessibility(string access, string reason)
    {
        var message = Only(
            "public class Body { [Check(nameof(M))] public string? V { get; set; } "
            + $"{access} static bool M(string? v) => true; }}",
            referenced: false);

        Assert.Contains($"'M' is not accessible from the generated code {reason}", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] the signature of a ref parameter is written with its modifier")]
    public void A_ref_parameter_is_written_with_its_modifier()
    {
        var message = Only(
            "public sealed class Body { [Check(nameof(M))] public string? V { get; set; } "
            + "public static bool M(ref string? v) => true; }",
            referenced: false);

        Assert.Contains("'M' is declared as 'bool M(ref string?)'", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a private holder named by a referenced base is fixed in that assembly")]
    public void A_private_holder_named_by_a_referenced_base_is_fixed_there()
    {
        var library = GeneratorCompileHarness.Compile(
            "PointsPrivate_" + Guid.NewGuid().ToString("N"),
            "using Neemle.ApiLite.Validation;\nnamespace Lib;\npublic class RemoteHid {\n"
            + " [Check(typeof(Hid), \"Ok\")] public string? V { get; set; }\n"
            + " private static class Hid { public static bool Ok(string? v) => true; } }",
            GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        var compilation = GeneratorCompileHarness.Compile(
            "PointsPrivateMain", Usings + "public sealed class Heir : Lib.RemoteHid { }",
            [.. GeneratorCompileHarness.PlatformReferences(), library.ToMetadataReference()], uniqueName: false);

        var message = Assert.Single(
            GeneratorCompileHarness.Run(compilation, new ValidationGenerator()).Diagnostics).GetMessage();

        Assert.Contains("cannot be named from the generated code", message, Ordinal);
        Assert.Contains("written in the referenced assembly 'PointsPrivate_", message, Ordinal);
        Assert.Contains(", so it can only be fixed there", message, Ordinal);
        Assert.DoesNotContain("Name a type that is public or internal", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a qualified name names the last dot as the one that separates the type")]
    public void A_qualified_name_splits_at_the_last_dot()
    {
        var message = Only(Body("[Check(\"N.RulesC.Ok\")]"), referenced: false);

        Assert.Contains("Write Check(typeof(N.RulesC), nameof(N.RulesC.Ok))", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] an object parameter accepts a member of an interface type")]
    public void An_object_parameter_accepts_a_member_of_an_interface_type()
    {
        var messages = Run(
            "public interface IThing { }\n"
            + "public sealed class Body { [Check(nameof(M))] public IThing? V { get; set; } "
            + "public static bool M(object? v) => true; }",
            referenced: false);

        Assert.Empty(messages);
    }
}
