using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckReferencedFaultsTests
{
    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    private const string Library = "using System;\nusing Neemle.ApiLite.Validation;\nnamespace Lib;\n"
        + "public interface IRemote { static abstract bool SA(string? v); }\n"
        + "public class Gen<T> { public static bool Ok(string? v) => true; }\n"
        + "public class RemoteRules {\n"
        + " [Obsolete(\"x\", true)] public static bool Old(string? v) => true;\n"
        + " [Obsolete(\"x\")] public static bool Warn(string? v) => true;\n"
        + " public static bool Two(string? v) => true; public static bool Two(int v) => true;\n"
        + " public bool Inst(string? v) => true; public static int Wrong(string? v) => 1; }\n"
        + "public class RemoteBase {\n"
        + " [Check(typeof(RemoteRules), \"Old\")] public string? A { get; set; } }";

    private static MetadataReference Image()
    {
        var library = GeneratorCompileHarness.Compile(
            "RefLib_" + Guid.NewGuid().ToString("N"), Library, GeneratorCompileHarness.PlatformReferences(),
            uniqueName: false);
        using var stream = new MemoryStream();
        Assert.True(library.Emit(stream).Success);
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static Diagnostic[] Run(string declarations)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "RefMain_" + Guid.NewGuid().ToString("N"), Usings + declarations,
            [.. GeneratorCompileHarness.PlatformReferences(), Image()]);
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        Assert.All(run.Diagnostics, d => Assert.Equal("APILITE044", d.Id));
        return [.. run.Diagnostics];
    }

    private static string Only(string holder, string method) => Assert.Single(Run(
        $"public sealed class Body {{ [Check(typeof({holder}), \"{method}\")] public string? V {{ get; set; }} }}"))
        .GetMessage();

    private static void AssertEditedElsewhere(string message)
    {
        Assert.Contains("The method is in the referenced assembly 'RefLib_", message, Ordinal);
        Assert.Contains("name it with Check(typeof(YourType), nameof(YourType.Method))", message, Ordinal);
        Assert.DoesNotContain("Make it public", message, Ordinal);
        Assert.DoesNotContain("make it public", message, Ordinal);
        Assert.DoesNotContain("InternalsVisibleTo", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] an obsolete-as-error method of a referenced assembly is not told to be "
                        + "made public")]
    public void An_obsolete_method_of_a_referenced_holder_is_replaced_in_source()
    {
        var message = Only("Lib.RemoteRules", "Old");

        Assert.Contains(
            "'Old' is not accessible from the generated code (it is obsolete as an error)", message, Ordinal);
        AssertEditedElsewhere(message);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] an obsolete-as-error method named by a referenced base is fixed in "
                        + "that assembly")]
    public void An_obsolete_method_named_by_a_referenced_base_is_fixed_there()
    {
        var message = Assert.Single(Run("public sealed class Heir : Lib.RemoteBase { }")).GetMessage();

        Assert.Contains("(it is obsolete as an error)", message, Ordinal);
        Assert.Contains("written in the referenced assembly 'RefLib_", message, Ordinal);
        Assert.DoesNotContain("Make it public", message, Ordinal);
        Assert.DoesNotContain("InternalsVisibleTo", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] an obsolete method that only warns is taken")]
    public void An_obsolete_warning_is_not_a_refusal()
    {
        Assert.Empty(Run(
            "public sealed class Body { [Check(typeof(Lib.RemoteRules), \"Warn\")] public string? V { get; set; } }"));
    }

    [Theory(DisplayName = "[UC-025] [SEC][UC-028] a fault of the method of a referenced holder is fixed by declaring "
                          + "one in source")]
    [InlineData("Lib.RemoteRules", "Two", "'Two' names 2 methods")]
    [InlineData("Lib.RemoteRules", "Inst", "'Inst' is an instance method")]
    [InlineData("Lib.RemoteRules", "Wrong", "'Wrong' is declared as 'int Wrong(string?)'")]
    [InlineData("Lib.IRemote", "SA", "static abstract or static virtual member")]
    public void A_wrong_method_of_a_referenced_holder_is_replaced_in_source(string holder, string method, string why)
    {
        var message = Only(holder, method);

        Assert.Contains(why, message, Ordinal);
        AssertEditedElsewhere(message);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a generic holder of a referenced assembly is replaced by a plain one")]
    public void A_generic_holder_of_a_referenced_assembly_is_refused()
    {
        var message = Only("Lib.Gen<int>", "Ok");

        Assert.Contains("is a generic type, or nested in one", message, Ordinal);
        Assert.Contains("Check(typeof(Holder), nameof(Method))", message, Ordinal);
    }
}
