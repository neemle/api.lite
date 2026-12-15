using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationCheckAccessAdviceTests
{
    private const string Usings =
        "using System;\nusing System.Collections.Generic;\nusing Neemle.ApiLite;\nusing Neemle.ApiLite.Validation;\n"
        + "namespace Probe;\n";

    private const string Grant = "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"AdviceMain\")]\n";

    private const string Names = "Pv|PP|Prot|In|PI";

    private static string Library(string grant, string pv, string pp, string prot, string inner, string pi) =>
        "using Neemle.ApiLite.Validation;\n" + grant + "namespace Lib;\npublic class RemoteRules {\n"
        + $" {pv} static bool Pv(string? v) => true; {pp} static bool PP(string? v) => true;\n"
        + $" {prot} static bool Prot(string? v) => true; {inner} static bool In(string? v) => true;\n"
        + $" {pi} static bool PI(string? v) => true; }}\n"
        + "public class RemoteBase {\n"
        + " [Check(nameof(Hidden))] public string? A { get; set; }\n"
        + " private static bool Hidden(string? v) => true; }";

    private static readonly string[] Props = [.. Names.Split('|').Select(name =>
        $" [Check(typeof(Lib.RemoteRules), \"{name}\")] public string? {name}Value {{ get; set; }}")];

    private static MetadataReference Image(string source)
    {
        var library = GeneratorCompileHarness.Compile(
            "AdviceLib_" + Guid.NewGuid().ToString("N"), source, GeneratorCompileHarness.PlatformReferences(),
            uniqueName: false);
        using var stream = new MemoryStream();
        Assert.True(library.Emit(stream).Success);
        return MetadataReference.CreateFromImage(stream.ToArray());
    }

    private static Dictionary<string, string> Consume(string library, string extra = "")
    {
        var compilation = GeneratorCompileHarness.Compile(
            "AdviceMain", Usings + $"public class Body {{{string.Concat(Props)} }}\n{extra}",
            [.. GeneratorCompileHarness.PlatformReferences(), Image(library)], uniqueName: false);
        var run = GeneratorCompileHarness.Run(compilation, new ValidationGenerator());
        Assert.All(run.Diagnostics, d => Assert.Equal("APILITE044", d.Id));
        return run.Diagnostics.Select(d => d.GetMessage()).ToDictionary(
            m => Names.Split('|').Single(name => m.Contains($"'{name}'", Ordinal)));
    }

    private const string NotThere = "the method is not there, or it is not public";

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] without a grant each access kind is told the one fix that works")]
    public void Each_kind_gets_its_own_advice()
    {
        var messages = Consume(
            Library("", "private", "private protected", "protected", "internal", "protected internal"));

        Assert.Equal(["In", "PI", "PP", "Prot", "Pv"], messages.Keys.Order(StringComparer.Ordinal));
        foreach (var name in new[] { "Pv", "In" })
        {
            Assert.Contains(NotThere, messages[name], Ordinal);
            Assert.Contains("Fix the name if it is a typo", messages[name], Ordinal);
            Assert.Contains(
                "if the method is internal or protected internal, have the assembly", messages[name], Ordinal);
            Assert.Contains(
                "if it is private, protected or private protected, make it public in", messages[name], Ordinal);
            Assert.Contains("(InternalsVisibleTo does not help those)", messages[name], Ordinal);
        }

        Assert.Contains("InternalsVisibleTo does not help", messages["PP"], Ordinal);
        Assert.DoesNotContain("grant InternalsVisibleTo to this one, or make it public", messages["PP"], Ordinal);
        Assert.Contains("(it is protected)", messages["Prot"], Ordinal);
        Assert.Contains("InternalsVisibleTo does not help a private, protected or", messages["Prot"], Ordinal);
        Assert.DoesNotContain("grant InternalsVisibleTo to this one, or make it public", messages["Prot"], Ordinal);
        Assert.Contains("(it is internal to another assembly)", messages["PI"], Ordinal);
        Assert.Contains("grant InternalsVisibleTo to this one, or make it public there", messages["PI"], Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a grant resolves internal and protected internal, and nothing else")]
    public void A_grant_helps_only_internal_and_protected_internal()
    {
        var messages = Consume(
            Library(Grant, "private", "private protected", "protected", "internal", "protected internal"));

        Assert.Equal(["PP", "Prot", "Pv"], messages.Keys.Order(StringComparer.Ordinal));
        Assert.Contains("(it is private protected)", messages["PP"], Ordinal);
        Assert.Contains("(it is protected)", messages["Prot"], Ordinal);
        Assert.All(
            new[] { messages["PP"], messages["Prot"] },
            m => Assert.Contains("InternalsVisibleTo does not help a private, protected or", m, Ordinal));
        Assert.Contains(NotThere, messages["Pv"], Ordinal);
    }

    [Fact(DisplayName = "[UC-025] making each method public, as the advice says, resolves all of them")]
    public void Making_them_public_resolves_every_kind()
    {
        Assert.Empty(Consume(Library("", "public", "public", "public", "public", "public")));
    }

    [Fact(DisplayName = "[UC-025] [SEC][UC-028] a base of another assembly with a private method is told where the "
                        + "fix is")]
    public void A_private_method_of_a_referenced_base_is_fixed_there()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "AdviceHeir", Usings + "public sealed class Heir : Lib.RemoteBase { }",
            [.. GeneratorCompileHarness.PlatformReferences(),
                Image(Library("", "public", "public", "public", "public", "public"))], uniqueName: false);

        var message = Assert.Single(GeneratorCompileHarness.Run(compilation, new ValidationGenerator()).Diagnostics)
            .GetMessage();

        Assert.Contains("written in the referenced assembly 'AdviceLib_", message, Ordinal);
        Assert.Contains("(InternalsVisibleTo does not help those)", message, Ordinal);
    }

    [Theory(DisplayName = "[UC-025] in this assembly a private, protected or private protected method is made "
                          + "internal")]
    [InlineData("private")]
    [InlineData("protected")]
    [InlineData("private protected")]
    public void Own_methods_are_made_internal(string access)
    {
        string Source(string modifier) => Usings
            + "public class Body { [Check(nameof(M))] public string? V { get; set; } "
            + $"{modifier} static bool M(string? v) => true; }}";
        var hidden = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("AdviceOwn", Source(access), GeneratorCompileHarness.PlatformReferences()),
            new ValidationGenerator());
        var fixedUp = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "AdviceOwn", Source("internal"), GeneratorCompileHarness.PlatformReferences()),
            new ValidationGenerator());

        Assert.Contains("Make it public or internal", Assert.Single(hidden.Diagnostics).GetMessage(), Ordinal);
        Assert.Empty(fixedUp.Diagnostics);
    }
}
