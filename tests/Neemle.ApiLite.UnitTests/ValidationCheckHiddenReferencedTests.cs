using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckHiddenReferencedTests
{
    private const string Ok = "public static bool Ok(string? v) => true;";

    private static string Run(string source, string library, bool grant = false)
    {
        var name = "HidMain_" + Guid.NewGuid().ToString("N");
        var lib = GeneratorCompileHarness.Compile(
            "HidLib_" + Guid.NewGuid().ToString("N"),
            "using System;\nusing Neemle.ApiLite.Validation;\n"
            + (grant ? $"[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"{name}\")]\n" : "")
            + "namespace Lib;\n" + library,
            GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        using var stream = new MemoryStream();
        Assert.True(lib.Emit(stream).Success);
        var compilation = GeneratorCompileHarness.Compile(
            name, "using System;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n" + source,
            [.. GeneratorCompileHarness.PlatformReferences(), MetadataReference.CreateFromImage(stream.ToArray())],
            uniqueName: false);
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        Assert.All(run.Diagnostics, d => Assert.Equal("APILITE044", d.Id));
        return string.Join("\n", run.Diagnostics.Select(d => d.GetMessage()));
    }

    private static string Library(string access) =>
        $"public class Outer {{ {access} class B {{ {Ok} }} {access} class Der : B {{ "
        + "[Check(nameof(Ok))] public string? V { get; set; } } }";

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a method of a protected type, with the attribute in the referenced "
                        + "assembly, is fixed there")]
    public void A_hidden_method_with_the_attribute_in_a_referenced_assembly_is_fixed_there()
    {
        var message = Run("public class X : Lib.Outer { class H : Der { } }", Library("protected"));

        Assert.Contains("'Ok' is not accessible from the generated code", message, Ordinal);
        Assert.Contains("The attribute is written in the referenced assembly 'HidLib_", message, Ordinal);
        Assert.Contains(", so it can only be fixed there", message, Ordinal);
        Assert.DoesNotContain("Move it", message, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a method of a protected type of a referenced assembly is replaced in "
                        + "source, and that builds")]
    public void A_hidden_method_of_a_referenced_assembly_is_replaced_in_source()
    {
        const string use = "public class X : Lib.Outer { class H : B { [Check(nameof(Ok))] "
            + "public string? V { get; set; } } }";
        var message = Run(use, Library("protected"));

        Assert.Contains("The method is in the referenced assembly 'HidLib_", message, Ordinal);
        Assert.Contains("declare a method of that form in source on a type of this assembly", message, Ordinal);
        Assert.DoesNotContain("Move it", message, Ordinal);
        const string replaced = "public class Mine { public static bool Ok(string? v) => true; }\n"
            + "public class X : Lib.Outer { class H : B { [Check(typeof(Mine), nameof(Mine.Ok))] "
            + "public string? V { get; set; } } }";
        Assert.Equal("", Run(replaced, Library("protected")));
    }

    [Theory(DisplayName = "[UC-025] [SEC][UC-028] a method of a type that is internal to a referenced assembly is "
                          + "granted or made public there, and the grant builds")]
    [InlineData("public class X : Lib.Outer { class H : Der { } }")]
    [InlineData("public class X : Lib.Outer { class H : B { [Check(nameof(Ok))] public string? V { get; set; } } }")]
    public void A_method_of_a_type_internal_to_a_referenced_assembly_is_granted(string source)
    {
        var message = Run(source, Library("protected internal"));

        Assert.Contains("it is internal to another assembly", message, Ordinal);
        Assert.Contains("make the type public, or grant InternalsVisibleTo to this assembly", message, Ordinal);
        Assert.DoesNotContain("Move it", message, Ordinal);
        var granted = Run(source, Library("protected internal"), grant: true);
        Assert.True(granted.Length == 0, granted);
    }
}
