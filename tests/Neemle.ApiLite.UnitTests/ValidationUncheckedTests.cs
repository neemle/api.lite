using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ValidationItemsTests;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationUncheckedTests
{
    private const string Hidden = "it is private, protected or file-local, or nested in such a type";

    private const string Obsolete = "it is obsolete as an error, or nested in such a type";

    private const string Ruled = "{ [Required] public string? V { get; set; } [MaxItems(1)] public int[]? W { get; set; } }";

    private static string[] Errors(GeneratorCompileHarness.Outcome outcome) =>
        [.. outcome.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id + " " + d.GetMessage())];

    private static INamedTypeSymbol Named(GeneratorCompileHarness.Outcome outcome, string name) =>
        outcome.Output.GetSymbolsWithName(name, SymbolFilter.Type).OfType<INamedTypeSymbol>().Single();

    [Theory(DisplayName = "[SEC][UC-025] a type the generated validator cannot name gets none and breaks no build")]
    [InlineData("public class O { private sealed class Body " + Ruled + " }", Hidden)]
    [InlineData("public class O { protected sealed class Body " + Ruled + " }", Hidden)]
    [InlineData("public class O { private protected sealed class Body " + Ruled + " }", Hidden)]
    [InlineData("public class O { private sealed class P { public sealed class Body " + Ruled + " } }", Hidden)]
    [InlineData("public class O { sealed record Body([property: MaxItems(100)] string[] Rows); }", Hidden)]
    [InlineData("file sealed class Body " + Ruled, Hidden)]
    [InlineData("file static class O { public sealed class Body " + Ruled + " }", Hidden)]
    [InlineData("[Obsolete(\"no\", true)] public sealed class Body " + Ruled, Obsolete)]
    [InlineData("[Obsolete(\"no\", true)] public class O { public sealed class Body " + Ruled + " }", Obsolete)]
    [InlineData("public sealed class Body " + Ruled, null)]
    [InlineData("[Obsolete] public sealed class Body " + Ruled, null)]
    [InlineData("[Obsolete(\"old\")] public sealed class Body " + Ruled, null)]
    [InlineData("[Obsolete(\"old\", false)] public sealed class Body " + Ruled, null)]
    [InlineData("internal sealed class Body " + Ruled, null)]
    [InlineData("public class O { internal sealed class Body " + Ruled + " }", null)]
    [InlineData("public class O { protected internal sealed class Body " + Ruled + " }", null)]
    [InlineData("internal class O { public sealed class Body " + Ruled + " }", null)]
    public void A_type_the_validator_cannot_name_gets_none(string declaration, string? reason)
    {
        var outcome = Generate(declaration);
        var type = Named(outcome, "Body");

        Assert.Empty(outcome.Diagnostics);
        Assert.Empty(Errors(outcome));
        Assert.Equal(reason, ValidationGenerator.NoValidatorReason(type));
        Assert.Equal(reason is null, ValidationGenerator.HasValidator(type));
        Assert.True(ValidationGenerator.HasRules(type));
    }

    [Theory(DisplayName = "[SEC][UC-025] a property that is obsolete as an error is APILITE032 and breaks no build")]
    [InlineData("[Obsolete(\"no\", true)] [Required] public string? V { get; set; }")]
    [InlineData("[Required] public string? V { [Obsolete(\"no\", true)] get; set; }")]
    public void An_obsolete_property_is_reported(string member)
    {
        var outcome = Generate($$"""public sealed class Body { {{member}} }""");

        var diagnostic = Assert.Single(outcome.Diagnostics);
        Assert.Equal("APILITE032", diagnostic.Id);
        Assert.Contains("it is obsolete as an error", diagnostic.GetMessage(), Ordinal);
        Assert.Empty(Errors(outcome));
    }

    [Fact(DisplayName = "a body of a type the validator cannot name is APILITE030 with the reason")]
    public void A_body_of_a_hidden_type_is_reported()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "UncheckedHiddenBody",
            """
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            using Neemle.ApiLite.Validation;
            namespace Probe;
            [ApiController("o")]
            public sealed class O
            {
                private sealed record Batch([property: MaxItems(1)] string[] Rows);
                [Post("x")] public Task<Outcome<string>> Set(Batch body) => null!;
            }
            """,
            GeneratorCompileHarness.PlatformReferences(),
            doesNotCompile: new GeneratorCompileHarness.Uncompilable(
                "the body's type is private to its controller, so the validator cannot name it",
                "CS0051 Inconsistent accessibility: parameter type 'O.Batch'"));

        var run = GeneratorCompileHarness.Run(compilation, new ApiGenerator(), new ValidationGenerator());

        var unchecked_ = Assert.Single(run.Diagnostics, d => d.Id == "APILITE030");
        Assert.Contains(Hidden, unchecked_.GetMessage(), Ordinal);
    }

    private const string Named1 = "public interface INamed { [Required] string? Name { get; } }\n";

    [Theory(DisplayName = "[SEC][UC-025] an interface rule that the validator of an implementing type does not read "
                          + "is APILITE032")]
    [InlineData("public sealed record Body(string? Name) : INamed;")]
    [InlineData("public sealed class Body : INamed { public string? Name { get; set; } }")]
    [InlineData("public struct Body : INamed { public string? Name { get; set; } }")]
    [InlineData("public sealed class Body : INamed { [Email] public string? Name { get; set; } }")]
    [InlineData("public sealed class Body : INamed { string? INamed.Name => null; }")]
    [InlineData("public class Body : INamed { public string? Name { get; set; } } public class Big : Body { }")]
    [InlineData("""
        public abstract class Root : INamed { public abstract string? Name { get; set; } }
        public class Body : Root { public override string? Name { get; set; } }
        public class Big : Body { }
        """)]
    [InlineData("public interface IMore : INamed { } public sealed class Body : IMore { public string? Name { get; set; } }")]
    public void An_unread_interface_rule_is_reported(string declarations)
    {
        var outcome = Generate(Named1 + declarations);

        var diagnostic = Assert.Single(outcome.Diagnostics);
        Assert.Equal(("APILITE032", DiagnosticSeverity.Warning), (diagnostic.Id, diagnostic.Severity));
        Assert.StartsWith("The property 'INamed.Name' carries", diagnostic.GetMessage(), Ordinal);
        Assert.Contains("'Probe.Body'", diagnostic.GetMessage(), Ordinal);
        Assert.Contains("not those of an interface it implements", diagnostic.GetMessage(), Ordinal);
    }

    [Theory(DisplayName = "an interface rule that the implementing property states again is silent")]
    [InlineData("public sealed class Body : INamed { [Required] public string? Name { get; set; } }")]
    [InlineData("public sealed record Body([property: Required] string? Name) : INamed;")]
    [InlineData("public sealed class Body : INamed { [Required(ErrorMessage = \"own\")] public string? Name { get; set; } }")]
    [InlineData("""
        public class Root : INamed { [Required] public virtual string? Name { get; set; } }
        public class Body : Root { public override string? Name { get; set; } }
        """)]
    [InlineData("""
        public abstract class Root : INamed { public abstract string? Name { get; set; } }
        public class Body : Root { [Required] public override string? Name { get; set; } }
        """)]
    [InlineData("public interface IOther : INamed { }")]
    public void A_restated_interface_rule_is_silent(string declarations) =>
        Assert.Empty(Generate(Named1 + declarations).Diagnostics);

    [Theory(DisplayName = "[UC-025] a restated interface rule with another bound is APILITE032")]
    [InlineData("[MaxItems(3)]", "[MaxItems(100)]")]
    [InlineData("[MinItems(1)]", "")]
    [InlineData("[Required, MinItems(1)]", "[MinItems(1)]")]
    public void Another_bound_is_not_the_interface_rule(string onInterface, string onType)
    {
        var outcome = Generate($$"""
            public interface IRows { {{onInterface}} List<int>? Rows { get; } }
            public sealed class Body : IRows { {{onType}} public List<int>? Rows { get; set; } }
            """);

        Assert.Equal("APILITE032", Assert.Single(outcome.Diagnostics).Id);
    }

    [Fact(DisplayName = "a default interface property that nothing implements is APILITE032")]
    public void A_default_interface_property_is_reported()
    {
        var outcome = Generate("""
            public interface IDefault { [Required] string? Name => null; }
            public sealed class Body : IDefault { }
            """);

        Assert.Equal("APILITE032", Assert.Single(outcome.Diagnostics).Id);
    }

    private static readonly GeneratorCompileHarness.Uncompilable NotImplemented = new(
        "the type names the interface and does not implement it",
        "CS0535 'Body' does not implement interface member 'INamed.Name'");

    [Fact(DisplayName = "an interface rule on a type that does not yet implement the member is APILITE032")]
    public void A_missing_implementation_is_reported()
    {
        var outcome = Generate("""
            public interface INamed { [Required] string? Name { get; } }
            public sealed class Body : INamed { }
            """, NotImplemented);

        Assert.Equal("APILITE032", Assert.Single(outcome.Diagnostics).Id);
    }

    [Theory(DisplayName = "an interface rule the interface itself is refused for gets no second report")]
    [InlineData("[MinItems(1)] string? Name { get; }", "APILITE042")]
    [InlineData("[Required(ErrorMessage = \"{No}\")] string? Name { get; }", "APILITE041")]
    public void A_faulty_interface_rule_is_reported_once(string member, string id)
    {
        var outcome = Generate($$"""
            public interface IBad { {{member}} }
            public sealed class Body : IBad { public string? Name { get; set; } }
            """);

        Assert.Equal(id, Assert.Single(outcome.Diagnostics).Id);
    }

    [Theory(DisplayName = "[SEC][UC-025] a body with interface rules that gets no validator counts as having rules")]
    [InlineData("public sealed class Body<T> : INamed { public string? Name { get; set; } }", true)]
    [InlineData("public sealed class Body : INamed { public string? Name { get; set; } }", true)]
    [InlineData("public sealed class Body { public string? Name { get; set; } }", false)]
    public void Interface_rules_count_as_rules(string declaration, bool rules)
    {
        var outcome = Generate(Named1 + declaration);

        Assert.Equal(rules, ValidationGenerator.HasRules(Named(outcome, "Body")));
    }
}
