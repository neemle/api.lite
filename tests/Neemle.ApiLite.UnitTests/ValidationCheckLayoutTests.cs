using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckLayoutTests
{
    private const string SourcePath = "/proj/Probe.cs";

    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    private static readonly GeneratorCompileHarness.Uncompilable Unusable = new(
        "rows name a check method, a base or a cycle of bases the compiler refuses",
        "CS0619 'Old' is obsolete",
        "CS0146 Circular base type dependency involving 'Cyc",
        "CS0103 The name 'Gone' does not exist");

    private static CSharpCompilation Build(string declarations, params MetadataReference[] more) =>
        GeneratorCompileHarness.Compile(
            "ValidationCheckLayout_" + Guid.NewGuid().ToString("N"),
            [GeneratorCompileHarness.Parse(Usings + declarations, path: SourcePath)],
            [.. GeneratorCompileHarness.PlatformReferences(), .. more], doesNotCompile: Unusable);

    private static void AssertCompiles(string declarations, params MetadataReference[] more) =>
        Assert.Empty(Build(declarations, more).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

    private static GeneratorCompileHarness.Outcome Generate(string declarations, params MetadataReference[] more) =>
        GeneratorCompileHarness.Run(Build(declarations, more), new ValidationGenerator());

    private static string[] Ids(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal)];

    private static string[] Ruled(string declarations, string type) =>
        [.. ValidationGenerator.RuledProperties(Build(declarations).GetTypeByMetadataName("Probe." + type)!)];

    private static ValidationRule[] Rules(string declarations, string type)
    {
        var compilation = Build(declarations);
        return [.. compilation.GetTypeByMetadataName("Probe." + type)!.GetMembers().OfType<IPropertySymbol>()
            .SelectMany(p => ValidationRules.Read(p, true, ValidationKinds.All, compilation.Assembly))];
    }

    [Fact(DisplayName = "[UC-025] on an Optional and a Clearable the method takes the value inside, read through the "
                        + "wrapper")]
    public void A_wrapper_is_read_through()
    {
        const string declarations = "public sealed class Body {"
            + " [Check(nameof(Text))] public Optional<string> V { get; set; }"
            + " [Check(nameof(Number))] public Clearable<int> W { get; set; }"
            + " public static bool Text(string v) => true; public static bool Number(int v) => true; }";

        AssertCompiles(declarations);

        var run = Generate(declarations);
        var rules = Rules(declarations, "Body");

        Assert.Empty(run.Diagnostics);
        Assert.Equal(
            [ValidationPresence.OptionalInner, ValidationPresence.ClearableInner], rules.Select(r => r.Presence));
        Assert.Equal(
            ["APILITE044"],
            Ids(Generate(declarations.Replace("bool Number(int v)", "bool Number(string v)", Ordinal))));
    }

    [Fact(DisplayName = "[UC-025] two Checks on one member are two rules, and only the one that fails is reported")]
    public void Two_checks_are_judged_each()
    {
        const string declarations = "public sealed class Body { [Check(nameof(Yes)), Check(nameof(Gone))] "
            + "public string? V { get; set; } public static bool Yes(string? v) => true; }";

        var run = Generate(declarations);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE044", diagnostic.Id);
        Assert.Equal("Check(nameof(Gone))", run.Output.SyntaxTrees.Single(t => t.FilePath == SourcePath).GetText()
            .ToString(diagnostic.Location.SourceSpan));
        Assert.Equal(["global::Probe.Body", "Yes", "bool"], Assert.Single(Rules(declarations, "Body")).Args);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a bad Check of a base is reported once, at the base, not again at "
                        + "each heir")]
    public void A_bad_check_of_a_base_is_reported_once()
    {
        const string declarations = "public class Base { [Check(nameof(Gone))] public string? V { get; set; } }\n"
            + "public class Mid : Base { }\npublic sealed class Body : Mid { }";

        Assert.Equal(["APILITE044"], Ids(Generate(declarations)));
    }

    [Fact(DisplayName = "[UC-025] a good Check of a base is a rule of every heir, and an override that restates it "
                        + "adds none twice")]
    public void A_good_check_of_a_base_is_inherited()
    {
        const string declarations = "public class Base { [Check(nameof(Ok))] public virtual string? V { get; set; } "
            + "public static bool Ok(string? v) => true; }\npublic sealed class Body : Base { }";

        AssertCompiles(declarations);

        Assert.Empty(Generate(declarations).Diagnostics);
        Assert.Equal(["V"], Ruled(declarations, "Body"));
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a generic base is judged at the closed type for the parameter, once")]
    public void A_generic_base_is_judged_at_the_closed_type()
    {
        const string declarations = "public static class Rules { public static bool Text(string v) => true; "
            + "public static bool Any(object? v) => true; }\n"
            + "public class Box<T> { [Check(typeof(Rules), nameof(Rules.Text))] public T V { get; set; } = default!; "
            + "[Check(typeof(Rules), nameof(Rules.Any))] public T W { get; set; } = default!; }\n"
            + "public sealed class Good : Box<string> { }\npublic sealed class Bad : Box<int> { }";

        var run = Generate(declarations);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE044", diagnostic.Id);
        Assert.Contains("'Text'", diagnostic.GetMessage(), Ordinal);
        Assert.Contains("'int'", diagnostic.GetMessage(), Ordinal);
        Assert.Equal(["V", "W"], Ruled(declarations, "Good"));
        Assert.Equal(["W"], Ruled(declarations, "Bad"));
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a method in the generic type of the member is refused once, at the "
                        + "declaration")]
    public void A_method_in_a_generic_type_is_refused_once()
    {
        const string declarations = "public class Box<T> { [Check(nameof(Ok))] public T V { get; set; } = default!; "
            + "public static bool Ok(T v) => true; }\npublic sealed class Body : Box<string> { }";

        var run = Generate(declarations);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Contains("is a generic type", diagnostic.GetMessage(), Ordinal);
    }

    [Theory(DisplayName = "[UC-025] [SEC][UC-028] a holder that is generic, hidden, an enum or an array is refused")]
    [InlineData("typeof(List<int>)", "is a generic type")]
    [InlineData("typeof(Gen<>)", "is a generic type")]
    [InlineData("typeof(Hid)", "cannot be named from the generated code")]
    [InlineData("typeof(DayOfWeek)", "is not a class, a struct or an interface")]
    [InlineData("typeof(int[])", "is not a class, a struct or an interface")]
    public void A_holder_that_cannot_declare_the_method_is_refused(string holder, string reason)
    {
        var declarations = "public class Gen<T> { }\n"
            + $"public sealed class Body {{ [Check({holder}, \"Ok\")] public string? V {{ get; set; }} "
            + "private static class Hid { public static bool Ok(string? v) => true; } }";

        var run = Generate(declarations);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE044", diagnostic.Id);
        Assert.Contains(reason, diagnostic.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a Check that is read by nothing is reported, as the other rules are")]
    public void A_check_nothing_reads_is_not_silent()
    {
        const string declarations = "public static class Rules { public static bool Ok(string? v) => true; }\n"
            + "public sealed class Hidden { [Check(typeof(Rules), \"Ok\")] public string? V { private get; set; } }\n"
            + "public sealed class Static { [Check(typeof(Rules), \"Ok\")] public static string? V { get; set; } }\n"
            + "public sealed class Ctor { public Ctor([Check(typeof(Rules), \"Ok\")] string v) { V = v; } "
            + "public string V { get; } }\n"
            + "public interface IRows { [Check(typeof(Rules), \"Ok\")] string? V { get; set; } }\n"
            + "public sealed class Impl : IRows { public string? V { get; set; } }";

        var run = Generate(declarations);

        Assert.Equal(["APILITE032", "APILITE032", "APILITE032", "APILITE049"], Ids(run));
    }

    [Fact(DisplayName = "[UC-025] a restated Check on an implementation of an interface is read, with no report")]
    public void A_restated_check_is_read()
    {
        const string declarations = "public static class Rules { public static bool Ok(string? v) => true; }\n"
            + "public interface IRows { [Check(typeof(Rules), \"Ok\")] string? V { get; set; } }\n"
            + "public sealed class Impl : IRows { [Check(typeof(Rules), \"Ok\")] public string? V { get; set; } }";

        AssertCompiles(declarations);

        Assert.Empty(Generate(declarations).Diagnostics);
        Assert.Single(Rules(declarations, "Impl"));
    }

    [Fact(DisplayName = "[UC-025] a struct and an interface can hold the method")]
    public void A_struct_and_an_interface_hold_a_method()
    {
        const string declarations = "public struct SRules { public static bool Ok(string? v) => true; }\n"
            + "public interface IRules { static bool Ok(string? v) => true; }\n"
            + "public sealed class Body { [Check(typeof(SRules), \"Ok\"), Check(typeof(IRules), \"Ok\")] "
            + "public string? V { get; set; } }";

        AssertCompiles(declarations);

        Assert.Empty(Generate(declarations).Diagnostics);
        Assert.Equal(2, Rules(declarations, "Body").Length);
    }

    [Theory(DisplayName = "[UC-025] [SEC][UC-028] a method of a generic or an obsolete base of the holder is refused")]
    [InlineData(
        "public class Shared<T> { public static bool Ok(string? v) => true; }\npublic class Rules : Shared<int> { }",
        "is declared in the generic type")]
    [InlineData("[Obsolete(\"x\", true)] public class Old { public static bool Ok(string? v) => true; }\n"
        + "public class Rules : Old { }", "is not accessible from the generated code")]
    public void A_base_of_the_holder_that_cannot_be_named_is_refused(string holder, string reason)
    {
        var declarations = holder + "\npublic sealed class Body { [Check(typeof(Rules), \"Ok\")] "
            + "public string? V { get; set; } }";

        var diagnostic = Assert.Single(Generate(declarations).Diagnostics);

        Assert.Equal("APILITE044", diagnostic.Id);
        Assert.Contains(reason, diagnostic.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a cycle in the inheritance of a holder or a member type ends the walk")]
    public void A_cycle_of_inheritance_ends_the_walk()
    {
        const string declarations = "public class CycA : CycB { }\npublic class CycB : CycA { }\n"
            + "public sealed class Body { [Check(typeof(CycA), \"Nope\")] public string? V { get; set; } "
            + "[Check(nameof(M))] public CycA? W { get; set; } public static bool M(string v) => true; }";

        var run = Generate(declarations);

        Assert.Equal(["APILITE044", "APILITE044"], Ids(run));
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a Check that fails on a property nothing reads is reported once, by "
                        + "044 alone")]
    public void A_bad_check_on_an_unreadable_property_is_reported_once()
    {
        const string declarations =
            "public sealed class Body { [Check(\"Gone\")] public string? V { private get; set; } }";

        Assert.Equal(["APILITE044"], Ids(Generate(declarations)));
    }

    private const string InheritedLibrary = "using Neemle.ApiLite.Validation;\nnamespace Lib;\n"
        + "internal static class Hidden { public static bool Ok(string? v) => true; }\n"
        + "public class Base {\n"
        + " [Check(typeof(Hidden), \"Ok\")] public string? A { get; set; }\n"
        + " [Check(\"Closed\")] public string? B { get; set; }\n"
        + " [Check(\"Open\")] public string? C { get; set; }\n"
        + " internal static bool Closed(string? v) => true; public static bool Open(string? v) => true; }";

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] the Check of a base in another assembly is judged from the assembly "
                        + "that inherits it")]
    public void An_inherited_check_is_judged_from_the_heir_assembly()
    {
        var reference = Library(InheritedLibrary, "CheckLibD_" + Guid.NewGuid().ToString("N"));

        var run = Generate("public sealed class Body : Lib.Base { }", reference);

        Assert.Equal(["APILITE044", "APILITE044"], Ids(run));
        Assert.Contains(run.Diagnostics, d => d.GetMessage().Contains("internal to another assembly", Ordinal));
        Assert.Contains(
            run.Diagnostics,
            d => d.GetMessage().Contains("Have the assembly 'CheckLibD_", Ordinal)
                && d.GetMessage().Contains("grant InternalsVisibleTo to this assembly", Ordinal));
        Assert.Contains(run.Diagnostics, d => d.GetMessage().Contains("'Closed' is not accessible", Ordinal));
        Assert.All(run.Diagnostics, d => Assert.Equal("Body", run.Output.SyntaxTrees
            .Single(t => t.FilePath == SourcePath).GetText().ToString(d.Location.SourceSpan)));
    }

    [Fact(DisplayName = "[UC-025] the Check of a base in another assembly that grants access resolves at the heir")]
    public void An_inherited_check_of_a_granting_assembly_resolves()
    {
        var source = InheritedLibrary.Replace(
            "namespace Lib;\n",
            "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"ConsumerD\")]\nnamespace Lib;\n",
            StringComparison.Ordinal);
        var reference = Library(source, "CheckLibE_" + Guid.NewGuid().ToString("N"));
        var compilation = GeneratorCompileHarness.Compile(
            "ConsumerD", Usings + "public sealed class Body : Lib.Base { }",
            [.. GeneratorCompileHarness.PlatformReferences(), reference], uniqueName: false);

        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        Assert.Empty(run.Diagnostics);
    }

    private static MetadataReference Library(string source, string name)
    {
        var library = GeneratorCompileHarness.Compile(
            name, source, GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        return library.ToMetadataReference();
    }

    private const string LibrarySource = "namespace Lib;\npublic static class Rules {"
        + " public static bool Open(string? v) => true; internal static bool Closed(string? v) => true; }\n"
        + "internal static class Inner { public static bool Open(string? v) => true; }";

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a public method of a referenced assembly resolves, an internal one is "
                        + "refused")]
    public void A_referenced_assembly_is_judged_for_access()
    {
        var reference = Library(LibrarySource, "CheckLibA_" + Guid.NewGuid().ToString("N"));
        const string declarations = "public sealed class Body {"
            + " [Check(typeof(Lib.Rules), \"Open\")] public string? A { get; set; }"
            + " [Check(typeof(Lib.Rules), \"Closed\")] public string? B { get; set; } }";

        var run = Generate(declarations, reference);

        var diagnostic = Assert.Single(run.Diagnostics);
        Assert.Equal("APILITE044", diagnostic.Id);
        Assert.Contains("'Closed' is not accessible from the generated code", diagnostic.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "[UC-025] a referenced assembly that grants InternalsVisibleTo is judged as this one")]
    public void A_referenced_assembly_that_grants_access_resolves()
    {
        var source = "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Consumer\")]\n" + LibrarySource;
        var reference = Library(source, "CheckLibB_" + Guid.NewGuid().ToString("N"));
        const string declarations = "public sealed class Body {"
            + " [Check(typeof(Lib.Rules), \"Closed\")] public string? B { get; set; } }";
        var compilation = GeneratorCompileHarness.Compile(
            "Consumer", Usings + declarations, [.. GeneratorCompileHarness.PlatformReferences(), reference],
            uniqueName: false);

        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        Assert.Empty(run.Diagnostics);
    }
}
