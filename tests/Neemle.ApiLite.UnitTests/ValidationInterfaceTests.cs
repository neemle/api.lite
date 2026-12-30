using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ValidationItemsTests;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationInterfaceTests
{
    private static string[] Errors(GeneratorCompileHarness.Outcome outcome) =>
        [.. outcome.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + " " + d.GetMessage())];

    private static string At(GeneratorCompileHarness.Outcome outcome, Diagnostic diagnostic) => outcome.Output
        .SyntaxTrees.Single(tree => tree.FilePath == diagnostic.Location.GetLineSpan().Path).GetText()
        .ToString(diagnostic.Location.SourceSpan);

    [Fact(DisplayName = "[SEC][UC-025] an interface rule on an open type parameter is judged at the closed heir of a "
                        + "generic base, once")]
    public void A_closed_generic_base_reports_the_rule_the_open_one_could_not_judge()
    {
        var outcome = Generate("""
            public interface IValue<T> { [Required] T Value { get; } }
            public class Box<T> : IValue<T> { public T Value { get; set; } = default!; }
            public class Body : Box<string> { }
            public class Leaf : Body { }
            """);

        var diagnostic = Assert.Single(outcome.Diagnostics);
        Assert.Equal("APILITE032", diagnostic.Id);
        Assert.Equal("Body", At(outcome, diagnostic));
        Assert.Contains("'IValue<string>.Value'", diagnostic.GetMessage(), Ordinal);
    }

    [Fact(DisplayName = "an interface rule that takes no type of the closed generic base is no report")]
    public void A_closed_generic_base_of_a_type_the_rule_does_not_take_is_silent()
    {
        var outcome = Generate("""
            public interface IValue<T> { [Required] T Value { get; } }
            public class Box<T> : IValue<T> { public T Value { get; set; } = default!; }
            public class Body : Box<bool> { }
            """);

        Assert.Empty(outcome.Diagnostics);
    }

    [Theory(DisplayName = "an interface rule the open generic base judges itself is not repeated by its closed heirs")]
    [InlineData("""
        public interface IBox<T> { [MinItems(1)] T[] Items { get; } }
        public class Box<T> : IBox<T> { public T[] Items { get; set; } = default!; }
        public class Body : Box<string> { }
        public class Leaf : Body { }
        """)]
    [InlineData("""
        public interface IBox<T> { [Required] string? Name { get; } }
        public class Box<T> : IBox<T> { public string? Name { get; set; } }
        public class Body : Box<string> { }
        """)]
    [InlineData("""
        public interface IValue { [Minimum(1)] int Value { get; } }
        public class Outer<T> { public class Inner : IValue { public int Value { get; set; } } }
        public class Body : Outer<string>.Inner { }
        """)]
    public void An_open_base_that_judges_the_rule_reports_it_once(string declarations)
    {
        var outcome = Generate(declarations);

        Assert.Equal("APILITE032", Assert.Single(outcome.Diagnostics).Id);
    }

    [Fact(DisplayName = "a generic body whose base leaves an interface rule unread is APILITE030, and the base is "
                        + "APILITE032")]
    public void A_generic_body_over_a_base_with_an_unread_interface_rule_is_unchecked()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "InterfaceGenericBody",
            """
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;
            namespace Probe;
            public interface IRows { [MinItems(2)] int[]? Rows { get; set; } }
            public class Base : IRows { public int[]? Rows { get; set; } }
            public class Env<T> : Base { }
            [ApiController("o")]
            public sealed class O
            {
                [Post("x")] public Task<Outcome<string>> Set(Env<int> body) => null!;
            }
            """,
            GeneratorCompileHarness.PlatformReferences());

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());

        Assert.Single(run.Diagnostics, d => d.Id == "APILITE030");
        var base_ = Assert.Single(run.Diagnostics, d => d.Id == "APILITE032");
        Assert.Contains("'Probe.Base'", base_.GetMessage(), Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-025] a property that is obsolete as an error somewhere down the override chain "
                          + "is APILITE032 and breaks no build")]
    [InlineData("[Obsolete(\"no\", true)] [Required] public virtual string? V { get; set; }")]
    [InlineData("[Required] public virtual string? V { [Obsolete(\"no\", true)] get; set; }")]
    public void An_override_of_an_obsolete_property_is_not_read(string member)
    {
        var outcome = Generate($$"""
            public class Under { {{member}} }
            public sealed class Body : Under { public override string? V { get; set; } }
            """);

        Assert.NotEmpty(outcome.Diagnostics);
        Assert.All(outcome.Diagnostics, d => Assert.Equal("APILITE032", d.Id));
        Assert.Empty(Errors(outcome));
        var body = outcome.Output.GetSymbolsWithName("Body", SymbolFilter.Type).OfType<INamedTypeSymbol>().Single();
        Assert.False(ValidationGenerator.HasValidator(body));
    }

    [Theory(DisplayName = "an interface rule restated with the other exclusive flag is APILITE032, and with the "
                          + "same flag silent")]
    [InlineData("[Minimum(5, Exclusive = true)]", "[Minimum(5)]", true)]
    [InlineData("[Minimum(5)]", "[Minimum(5, Exclusive = true)]", true)]
    [InlineData("[Minimum(5, Exclusive = true)]", "[Minimum(5, Exclusive = true)]", false)]
    [InlineData("[Minimum(5)]", "[Minimum(5)]", false)]
    public void The_exclusive_flag_is_part_of_the_restated_rule(string onInterface, string onType, bool reported)
    {
        var outcome = Generate($$"""
            public interface IBound { {{onInterface}} int Count { get; } }
            public sealed class Body : IBound { {{onType}} public int Count { get; set; } }
            """);

        Assert.Equal(reported ? ["APILITE032"] : [], outcome.Diagnostics.Select(d => d.Id));
    }

    private const string Named = "public interface INamed { [Required] string? Name { get; set; } }\n";

    private static readonly GeneratorCompileHarness.Uncompilable Unimplemented = new(
        "two rows name the interface on a type that does not implement it",
        "CS0535 'Base' does not implement interface member 'INamed.Name'",
        "CS8854 'Base' does not implement interface member 'INamed.Name.set'");

    [Theory(DisplayName = "[UC-025] an unread interface rule is reported where the layout first leaves it unread, and "
                          + "nowhere else")]
    [InlineData("public class Base : INamed { public string? Name { get; set; } } public class Heir : Base { }",
        "Base")]
    [InlineData("public class Base : INamed { public virtual string? Name { get; set; } } "
                + "public class Heir : Base { public override string? Name { get; set; } }", "Base")]
    [InlineData("public class Base : INamed { public virtual string? Name { get; set; } } "
                + "public class Heir : Base { [Required] public override string? Name { get; set; } }", "Base")]
    [InlineData("public class Base : INamed { public string? Name { get; set; } } "
                + "public class Heir : Base, INamed { }", "Base")]
    [InlineData("public class Base : INamed { public string? Name { get; set; } } "
                + "public class Heir : Base { public new string? Name { get; set; } }", "Base")]
    [InlineData("public class Base : INamed { public string? Name { get; set; } } "
                + "public class Heir : Base, INamed { public new string? Name { get; set; } }", "Base,Heir")]
    [InlineData("public class Base { public string? Name { get; set; } } public class Heir : Base, INamed { }", "Heir")]
    [InlineData("public record Base(string? Name) : INamed; public record Heir(string? Name, int N) : Base(Name);",
        "Base")]
    [InlineData("public class Outer { public class Base : INamed { public string? Name { get; set; } } } "
                + "public class Heir : Outer.Base { }", "Base")]
    [InlineData("public class Base : INamed { public string? Name { get; set; } } public class Env<T> : Base { }",
        "Base")]
    [InlineData("public abstract class Root : INamed { public abstract string? Name { get; set; } } "
                + "public class Mid : Root { public override string? Name { get; set; } } public class Leaf : Mid { }",
        "Mid")]
    [InlineData("public partial class Base : INamed { public string? Name { get; set; } } "
                + "public partial class Base { }", "Base")]
    [InlineData("public interface IMore : INamed { } public class Base : IMore { public string? Name { get; set; } } "
                + "public class Heir : Base, INamed { }", "Base")]
    [InlineData("public class Base : INamed { } public class Heir : Base { }", "Base")]
    public void An_unread_interface_rule_is_reported_once_where_it_first_is(string declarations, string where)
    {
        var outcome = Generate(Named + declarations, Unimplemented);

        Assert.All(outcome.Diagnostics, d => Assert.Equal("APILITE032", d.Id));
        Assert.Equal(where.Split(','), outcome.Diagnostics.Select(d => At(outcome, d)).Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "[UC-025] an unread interface rule of a base in a referenced assembly is reported at the "
                          + "first type of the project that inherits it")]
    [InlineData("public class Root : INamed { public string? Name { get; set; } }", "First")]
    [InlineData("public class Root<T> : INamed { public string? Name { get; set; } public T? Other { get; set; } }",
        "First")]
    public void A_referenced_base_is_reported_at_the_first_heir(string library, string where)
    {
        var references = GeneratorCompileHarness.PlatformReferences();
        var built = GeneratorCompileHarness.Compile(
            "InterfaceLibrary", "using Neemle.ApiLite.Validation;\nnamespace Lib;\n" + Named + library, references);
        var closed = library.Contains("Root<T>", Ordinal) ? "Root<int>" : "Root";
        var compilation = GeneratorCompileHarness.Compile(
            "InterfaceHost",
            [GeneratorCompileHarness.Parse(
                $"using Lib;\nnamespace Probe;\npublic class First : {closed} {{ }}\n"
                + "public class Second : First { }\npublic class Other : First { }", path: "/proj/Host.cs")],
            [.. references, GeneratorCompileHarness.ImageReference(built)]);

        var outcome = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());

        Assert.All(outcome.Diagnostics, d => Assert.Equal("APILITE032", d.Id));
        Assert.Equal(where.Split(','), outcome.Diagnostics.Select(d => At(outcome, d)));
    }

    [Theory(DisplayName = "an explicit implementation, with the rule stated or not, is reported once for its heirs")]
    [InlineData("public class Base : INamed { string? INamed.Name { get; set; } } public class Heir : Base { }", 1)]
    [InlineData("public class Base : INamed { [Required] string? INamed.Name { get; set; } } "
                + "public class Heir : Base { }", 1)]
    public void An_explicit_implementation_is_not_doubled(string declarations, int reports)
    {
        var outcome = Generate(Named + declarations);

        Assert.All(outcome.Diagnostics, d => Assert.Equal("APILITE032", d.Id));
        Assert.Equal(reports, outcome.Diagnostics.Length);
        Assert.Empty(Errors(outcome));
    }
}
