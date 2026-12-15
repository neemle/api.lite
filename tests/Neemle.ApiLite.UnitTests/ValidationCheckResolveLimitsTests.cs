using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckResolveLimitsTests
{
    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    private static CSharpCompilation Build(string declarations, params MetadataReference[] more) =>
        GeneratorCompileHarness.Compile(
            "ValidationCheckLimits_" + Guid.NewGuid().ToString("N"), Usings + declarations,
            [.. GeneratorCompileHarness.PlatformReferences(), .. more]);

    private static GeneratorCompileHarness.Outcome Generate(string declarations, params MetadataReference[] more) =>
        GeneratorCompileHarness.Run(Build(declarations, more), new ValidationGenerator());

    private static string Text(Diagnostic diagnostic) => diagnostic.GetMessage();

    private static string[] Messages(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Select(d => d.Id + " " + d.GetMessage())];

    private static ValidationRule[] Rules(string declarations, string type)
    {
        var compilation = Build(declarations);
        return [.. compilation.GetTypeByMetadataName("Probe." + type)!.GetMembers().OfType<IPropertySymbol>()
            .SelectMany(p => ValidationRules.Read(p, true, ValidationKinds.All, compilation.Assembly))];
    }

    private static MetadataReference Image(string source)
    {
        var library = GeneratorCompileHarness.Compile(
            "CheckImage_" + Guid.NewGuid().ToString("N"), source, GeneratorCompileHarness.PlatformReferences(),
            uniqueName: false);
        using var stream = new MemoryStream();
        Assert.True(library.Emit(stream).Success);
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    [Theory(DisplayName = "[UC-025] [SEC][UC-028] a static abstract or static virtual member of an interface is "
                          + "refused")]
    [InlineData("SA")]
    [InlineData("SV")]
    public void A_static_abstract_or_virtual_member_is_refused(string method)
    {
        var declarations = "public interface IHolder { static abstract bool SA(string? v); "
            + "static virtual bool SV(string? v) => true; }\n"
            + $"public sealed class Body {{ [Check(typeof(IHolder), \"{method}\")] public string? V {{ get; set; }} }}";

        var diagnostic = Assert.Single(Generate(declarations).Diagnostics);

        Assert.Equal("APILITE044", diagnostic.Id);
        Assert.Contains("static abstract or static virtual member", diagnostic.GetMessage(), Ordinal);
        Assert.Contains("Declare a static method with a body", diagnostic.GetMessage(), Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [SEC][UC-028] an overload and a ref variant are not unique in either order")]
    [InlineData("public static bool M(string? v) => true; public static bool M(ref string? v) => true;")]
    [InlineData("public static bool M(ref string? v) => true; public static bool M(string? v) => true;")]
    [InlineData("public static bool M(in string? v) => true; public static bool M(string? v) => true;")]
    public void A_ref_variant_is_a_second_method(string methods)
    {
        var declarations =
            $"public sealed class Body {{ [Check(nameof(M))] public string? V {{ get; set; }} {methods} }}";

        var diagnostic = Assert.Single(Generate(declarations).Diagnostics);

        Assert.Contains("'M' names 2 methods", diagnostic.GetMessage(), Ordinal);
        Assert.Empty(Rules(declarations, "Body"));
    }

    private const string Library = "using Neemle.ApiLite.Validation;\nnamespace Lib;\n"
        + "public static class Rules { internal static bool Closed(string? v) => true; "
        + "public static bool Open(string? v) => true; }\n"
        + "public class Base { [Check(\"Closed\")] public string? B { get; set; } "
        + "internal static bool Closed(string? v) => true; }";

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a method of a referenced assembly that is not public is named as not "
                        + "visible")]
    public void An_internal_method_of_a_referenced_image_names_the_remedy()
    {
        var reference = Image(Library);
        const string declarations = "public sealed class Body : Lib.Base { "
            + "[Check(typeof(Lib.Rules), \"Closed\")] public string? C { get; set; } "
            + "[Check(typeof(Lib.Rules), \"Open\")] public string? D { get; set; } }";

        var run = Generate(declarations, reference);

        Assert.Equal(2, run.Diagnostics.Length);
        Assert.All(run.Diagnostics, d => Assert.Contains("is visible on", d.GetMessage(), Ordinal));
        Assert.All(run.Diagnostics, d => Assert.Contains("referenced assembly 'CheckImage_", Text(d), Ordinal));
        Assert.All(run.Diagnostics, d => Assert.Contains("make it public in 'CheckImage_", Text(d), Ordinal));
        Assert.Single(run.Diagnostics, d => Text(d).Contains("in source on a type of this assembly", Ordinal));
        Assert.Single(run.Diagnostics, d => Text(d).Contains("written in the referenced assembly", Ordinal));
    }

    [Fact(DisplayName = "[UC-025] a name with a dot points at the form that names another type")]
    public void A_qualified_name_points_at_the_holder_form()
    {
        const string declarations = "public static class RulesC { public static bool Ok(string? v) => true; }\n"
            + "public sealed class Body { [Check(\"RulesC.Ok\")] public string? V { get; set; } }";

        var diagnostic = Assert.Single(Generate(declarations).Diagnostics);

        Assert.Contains("a method name holds no '.'", diagnostic.GetMessage(), Ordinal);
        Assert.Contains(
            "Write Check(typeof(RulesC), nameof(RulesC.Ok))", diagnostic.GetMessage(), Ordinal);
    }

    private static string Chain(int depth)
    {
        var text = new StringBuilder("public class D0 { public static bool Deep(string? v) => true; "
            + "public static bool Take(D0 v) => true; }\n");
        for (var i = 1; i < depth; i++) text.Append(Link(i));
        return text.ToString();
    }

    private static string Link(int i) => $"public class D{i} : D{i - 1} {{ }}\n";

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] the search climbs 256 types, takes a deeper chain as a limit, not as "
                        + "absence")]
    public void A_deep_chain_is_bounded_and_says_so()
    {
        var declarations = Chain(300)
            + "public sealed class Near { [Check(typeof(D100), \"Deep\")] public string? V { get; set; } }\n"
            + "public sealed class Far { [Check(typeof(D299), \"Deep\")] public string? V { get; set; } }\n"
            + "public sealed class Member { [Check(typeof(D0), \"Take\")] public D299? V { get; set; } }\n"
            + "public sealed class NearMember { [Check(typeof(D0), \"Take\")] public D100? V { get; set; } }";

        var run = Generate(declarations);

        Assert.Equal(2, run.Diagnostics.Length);
        Assert.Contains(Messages(run), m => m.Contains("deeper than that limit", Ordinal));
        Assert.Contains(Messages(run), m => m.Contains("deeper than the limit the search stops at", Ordinal));
        Assert.Single(Rules(declarations, "Near"));
        Assert.Single(Rules(declarations, "NearMember"));
        Assert.Empty(Rules(declarations, "Far"));
    }

    [Fact(DisplayName = "[UC-025] a method named like a C# keyword is carried escaped")]
    public void A_keyword_name_is_escaped()
    {
        const string declarations = "public sealed class Body { [Check(\"default\")] public string? V { get; set; } "
            + "public static bool @default(string? v) => true; }";

        var run = Generate(declarations);

        Assert.Empty(run.Diagnostics);
        Assert.Equal(["global::Probe.Body", "@default", "bool"], Assert.Single(Rules(declarations, "Body")).Args);
    }

    [Theory(DisplayName = "[UC-025] an ErrorMessage template that is not valid on a string? method is one finding, "
                          + "APILITE041")]
    [InlineData("{Value}")]
    [InlineData("")]
    public void A_bad_template_on_a_text_method_is_one_finding(string message)
    {
        var declarations = $"public sealed class Body {{ [Check(nameof(T), ErrorMessage = \"{message}\")] "
            + "public string? V { get; set; } public static string? T(string? v) => null; }";

        var diagnostic = Assert.Single(Generate(declarations).Diagnostics);

        Assert.Equal("APILITE041", diagnostic.Id);
        Assert.Empty(Rules(declarations, "Body"));
    }
}
