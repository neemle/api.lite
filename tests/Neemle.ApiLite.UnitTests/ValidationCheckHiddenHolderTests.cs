using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckHiddenHolderTests
{
    private const string Usings =
        "using System;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\nnamespace Probe;\n";

    private const string Base = "public class PubBase { public static bool Ok(string? v) => true; }\n";

    private static string[] Run(string declarations)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "HiddenMain_" + Guid.NewGuid().ToString("N"), Usings + declarations,
            GeneratorCompileHarness.PlatformReferences());
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        Assert.All(run.Diagnostics, d => Assert.Equal("APILITE044", d.Id));
        return [.. run.Diagnostics.Select(d => d.GetMessage())];
    }

    [Theory(DisplayName = "[UC-025] a type that is itself hidden resolves an inherited method named without a holder")]
    [InlineData("file class Hid : PubBase { [Check(nameof(Ok))] public string? V { get; set; } }")]
    [InlineData(
        "public class Outer { private class Hid : PubBase { "
        + "[Check(nameof(Ok))] public string? V { get; set; } } }")]
    public void A_hidden_type_resolves_an_inherited_method_named_without_a_holder(string declaration)
    {
        Assert.Empty(Run(Base + declaration));
    }

    [Theory(DisplayName = "[UC-025] a hidden holder named with typeof is refused and the advice builds")]
    [InlineData(
        "file class Hid : PubBase { }\n"
        + "file class Body { [Check(typeof(Hid), \"Ok\")] public string? V { get; set; } }")]
    [InlineData(
        "public class Outer { private class Hid : PubBase { }\n"
        + " private class Body { [Check(typeof(Hid), \"Ok\")] public string? V { get; set; } } }")]
    public void A_hidden_holder_named_with_typeof_is_refused_and_the_advice_builds(string declaration)
    {
        var message = Assert.Single(Run(Base + declaration));

        Assert.Contains("'Hid' cannot be named from the generated code", message, Ordinal);
        Assert.Contains("Name a type that is public or internal and not nested in a private one", message, Ordinal);
        Assert.Empty(Run(Base + declaration.Replace("typeof(Hid)", "typeof(PubBase)", Ordinal)));
    }

    [Fact(DisplayName = "[UC-025] a public holder that derives from the method's type is accepted in both spellings")]
    public void A_public_holder_is_accepted_in_both_spellings()
    {
        Assert.Empty(Run(Base + "public class Rules : PubBase { [Check(nameof(Ok))] public string? V { get; set; } }"));
        Assert.Empty(Run(
            Base + "public class Rules : PubBase { }\n"
            + "public sealed class Body { [Check(typeof(Rules), \"Ok\")] public string? V { get; set; } }"));
    }

    [Theory(DisplayName = "[UC-025] a method declared in a hidden type is refused in both spellings, advice builds")]
    [InlineData(
        "file class Hid { [Check(nameof(Ok))] public string? V { get; set; } "
        + "public static bool Ok(string? v) => true; }",
        "'Ok' is not accessible from the generated code", "name that type with Check(typeof(Type), nameof(Method))")]
    [InlineData(
        "file class Hid { public static bool Ok(string? v) => true; }\n"
        + "file class Body { [Check(typeof(Hid), \"Ok\")] public string? V { get; set; } }",
        "'Hid' cannot be named from the generated code", "Name a type that is public or internal")]
    public void A_method_declared_in_a_hidden_type_is_refused_and_the_advice_builds(
        string declaration, string why, string advice)
    {
        var message = Assert.Single(Run(declaration));

        Assert.Contains(why, message, Ordinal);
        Assert.Contains(advice, message, Ordinal);
        const string moved = "public class Moved { public static bool Ok(string? v) => true; }\n"
            + "file class Body { [Check(typeof(Moved), nameof(Moved.Ok))] public string? V { get; set; } }";
        Assert.Empty(Run(moved));
    }
}
