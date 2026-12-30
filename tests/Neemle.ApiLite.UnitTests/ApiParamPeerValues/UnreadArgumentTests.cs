using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-221: an argument of any attribute the generators read that names what another source generator writes. No
// generator sees it, so none may check or publish a default in its place: it is reported, and no generator throws.
[Trait("Layer", "Unit")]
public sealed class UnreadArgumentTests
{
    private const string Peer = """
        namespace Wire
        {
            public static class PeerTexts
            {
                public const string A = "a"; public const int N = 3;
                public const double D = 3; public const bool B = true;
            }
            public enum PeerKind { One }
            public static class PeerChecks { public static bool M(string value) => true; }
        }
        """;

    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Text.Json.Serialization;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Validation;
        /*assembly*/
        namespace Wire
        {
            public sealed record Row(int A);
            public static class RowView { public static string Render(Row row) => ""; }
            public static class Own { public const string Text = "own"; }
            public sealed class OwnNoteAttribute(string note) : Attribute;
            public sealed class GateAttribute(string permission) : Attribute;
            public sealed class ConverterNoteAttribute(string note) : JsonConverterAttribute;
            /*types*/
            [McpToolHost]
            public partial class Host : McpHost;
        }
        """;

    private const string Tool = "McpTool(\"a.b\", Description = \"d\", Mask = \"m\", View = typeof(RowView)";

    public static TheoryData<string, string> Rules => new()
    {
        { "[property: MaxLength(PeerTexts.N)] string Tag", "PeerTexts.N" },
        { "[property: MinLength(PeerTexts.N)] string Tag", "PeerTexts.N" },
        { "[property: MaxItems(PeerTexts.N)] string[] Tag", "PeerTexts.N" },
        { "[property: MinItems(PeerTexts.N)] string[] Tag", "PeerTexts.N" },
        { "[property: Minimum(PeerTexts.N)] int Tag", "PeerTexts.N" },
        { "[property: Maximum(PeerTexts.D)] double Tag", "PeerTexts.D" },
        { "[property: OneOf(new string[] { PeerTexts.A })] string Tag", "new string[] { PeerTexts.A }" },
        { "[property: OneOf(\"b\", PeerTexts.A)] string Tag", "PeerTexts.A" },
        { "[property: OneOf(typeof(PeerKind))] string Tag", "typeof(PeerKind)" },
        { "[property: Required(ErrorMessage = PeerTexts.A)] string Tag", "PeerTexts.A" },
        { "[property: Required(Code = PeerTexts.A)] string Tag", "PeerTexts.A" },
        { "[property: MaxLength(3, ErrorMessage = PeerTexts.A)] string Tag", "PeerTexts.A" },
        { "[property: Pattern(PeerTexts.A)] string Tag", "PeerTexts.A" },
        { "[property: Check(PeerTexts.A)] string Tag", "PeerTexts.A" },
        { "[property: Check(typeof(PeerChecks), \"M\")] string Tag", "typeof(PeerChecks)" },
    };

    public static TheoryData<string, string> Declarations => new()
    {
        { "[ApiController(PeerTexts.A)] public sealed class C { [Get(\"c\")] public void M() { } }", "PeerTexts.A" },
        { "[ApiController] public sealed class C { [Get(PeerTexts.A)] public void M() { } }", "PeerTexts.A" },
        { "[ApiController] public sealed class C { [Get(\"c\"), RequirePermission(PeerTexts.A)] "
            + "public void M() { } }", "PeerTexts.A" },
        { "[ApiController] public sealed class C { [Get(\"c\"), Authorize(Scheme = PeerTexts.A)] "
            + "public void M() { } }", "PeerTexts.A" },
        { "public sealed class C { [McpTool(PeerTexts.A, Description = \"d\", Mask = \"m\")] public void M() { } }",
            "PeerTexts.A" },
        { "public sealed class C { [McpTool(\"a.b\", Description = PeerTexts.A, Mask = \"m\")] "
            + "public void M() { } }", "PeerTexts.A" },
        { "public sealed class C { [" + Tool + "), McpDenialRows(PeerTexts.A)] public Task<Outcome<Row>> M() "
            + "=> throw null!; }", "PeerTexts.A" },
        { "public sealed class C { [" + Tool + ", Arguments = new[] { PeerTexts.A })] "
            + "public Task<Outcome<Row>> M(string a) => throw null!; }", "new[] { PeerTexts.A }" },
        { "public sealed class C { [JsonPropertyName(PeerTexts.A)] public string N { get; set; } = \"\"; }",
            "PeerTexts.A" },
        { "[ConverterNote(PeerTexts.A)] public sealed class C;", "PeerTexts.A" },
        { "[McpEvent(PeerTexts.A)] public sealed record E(int A);", "PeerTexts.A" },
        { "public sealed class C { [McpSchemaConst(PeerTexts.A)] public string K => \"k\"; }", "PeerTexts.A" },
        { "public sealed class C { [McpConfiguredMap(AllowsObjectValues = PeerTexts.B)] "
            + "public Dictionary<string, string> F { get; set; } = []; }", "PeerTexts.B" },
        { "public sealed class C { [McpSchemaConst((PeerKind)1)] public int K => 1; }", "(PeerKind)1" },
    };

    public static TheoryData<string, string> Assemblies => new()
    {
        { "[assembly: ApiRoutePrefix(PeerTexts.A)]", "PeerTexts.A" },
        { "[assembly: System.Reflection.AssemblyMetadata(\"Neemle.ApiLite.ModelFreePermissions.v1\", "
            + "Wire.PeerTexts.A)]", "Wire.PeerTexts.A" },
        { "[assembly: ApiLiteGate(typeof(Wire.PeerChecks))]", "typeof(Wire.PeerChecks)" },
        { "[assembly: ApiLiteModel(Wire.PeerTexts.A, typeof(Guid), typeof(Wire.Row))]", "Wire.PeerTexts.A" },
    };

    // What no generator of this package reads, and what every generator can read.
    public static TheoryData<string, string> Left => new()
    {
        { "", "[System.ComponentModel.Description(PeerTexts.A)] public sealed class C;" },
        { "", "[OwnNote(PeerTexts.A)] public sealed class C;" },
        { "[assembly: System.Reflection.AssemblyMetadata(\"Commit\", Wire.PeerTexts.A)]", "" },
        { "[assembly: System.Reflection.AssemblyMetadata(Wire.PeerTexts.A, \"x\")]", "" },
        { "", "[ApiController] public sealed class C { [Get(Own.Text + nameof(C))] public void M() { } }" },
        { "", "public sealed record P([property: OneOf(new string[0])] string A, "
            + "[property: OneOf(null!)] string B, [property: OneOf((string[])[Own.Text])] string C, "
            + "[property: MaxLength((int)3L)] string D, [property: OneOf(new[] { Own.Text })] string E);" },
        { "", "[JsonConverter(typeof(List<>))] public sealed class C;" },
        { "", "[McpEvent(\"e\", Arguments = typeof(Row[]))] public sealed record E(int A);" },
    };

    [Theory(DisplayName = "[APIL-221] a validation argument that cannot be read is APILITE070 and checks nothing")]
    [MemberData(nameof(Rules))]
    public void A_rule_is_refused_and_not_emitted(string member, string written)
    {
        var outcome = Run("", "public sealed record Put(" + member + "); [ApiController] public sealed class "
            + "Things { [Post(\"x\")] public void Read(Put put) { } }");

        var refusal = Assert.Single(outcome.Diagnostics, d => d.Id == "APILITE070");
        Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
        Assert.Contains("'" + written + "'", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("Tag", outcome.Text("ApiLite.Validators.g.cs"), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-221] an argument of a declaration that cannot be read is APILITE070")]
    [MemberData(nameof(Declarations))]
    public void A_declaration_is_refused(string types, string written) => Refused("", types, written);

    [Theory(DisplayName = "[APIL-221] an argument of an assembly attribute that cannot be read is APILITE070")]
    [MemberData(nameof(Assemblies))]
    public void An_assembly_attribute_is_refused(string assembly, string written) => Refused(assembly, "", written);

    [Theory(DisplayName = "[APIL-221] an argument the generators do not read, or can read, is not reported")]
    [MemberData(nameof(Left))]
    public void Nothing_else_is_reported(string assembly, string types) =>
        Assert.DoesNotContain(Run(assembly, types).Diagnostics, d => d.Id == "APILITE070");

    [Fact(DisplayName = "[APIL-221] an argument of a declared gate that cannot be read is APILITE070")]
    public void A_declared_gate_is_refused() => Refused(
        "[assembly: ApiLiteGate(typeof(Wire.GateAttribute))]",
        "[ApiController] public sealed class C { [Get(\"c\"), Gate(PeerTexts.A)] public void M() { } }",
        "PeerTexts.A");

    [Fact(DisplayName = "[APIL-221] APILITE070 is reported where the build turns it off")]
    public void It_cannot_be_turned_off()
    {
        var source = Source.Replace("/*assembly*/", "[assembly: ApiRoutePrefix(PeerTexts.A)]")
            .Replace("/*types*/", "");
        var compilation = GeneratorCompileHarness.Compile("Unread", source, McpGoldenReferences.All());
        var silenced = compilation.WithOptions(compilation.Options.WithSpecificDiagnosticOptions(
            [new KeyValuePair<string, ReportDiagnostic>("APILITE070", ReportDiagnostic.Suppress)]));

        var outcome = GeneratorCompileHarness.Run(
            silenced, new ApiGenerator(), new PeerTestDoubles.TextGenerator(Peer));

        Assert.Contains(outcome.Diagnostics, d => d.Id == "APILITE070" && !d.IsSuppressed);
    }

    [Fact(DisplayName = "[APIL-221] an attribute of a tree the compilation does not hold is not read")]
    public void A_node_of_another_tree_is_not_read()
    {
        var node = CSharpSyntaxTree.ParseText("[A(B.C)] class D;").GetRoot()
            .DescendantNodes().OfType<AttributeSyntax>().Single();
        var compilation = GeneratorCompileHarness.Compile("Other", "", McpGoldenReferences.All());

        Assert.Empty(UnreadArguments.Read(compilation, node, CancellationToken.None));
    }

    private static void Refused(string assembly, string types, string written)
    {
        var outcome = Run(assembly, types);

        Assert.Contains(outcome.Diagnostics, d => d.Id == "APILITE070" && d.Location != Location.None
            && d.Severity == DiagnosticSeverity.Error
            && d.GetMessage().Contains("'" + written + "'", StringComparison.Ordinal));
    }

    private static GeneratorCompileHarness.Outcome Run(string assembly, string types)
    {
        var source = Source.Replace("/*assembly*/", assembly).Replace("/*types*/", types);
        var compilation = GeneratorCompileHarness.Compile("Unread", source, McpGoldenReferences.All());

        var outcome = GeneratorCompileHarness.Run(
            compilation, new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new ValidationGenerator(),
            new JsonCodecGenerator(), new SeenMembersGenerator(), new RegistrationGenerator(),
            new PeerTestDoubles.TextGenerator(Peer));

        Assert.All(outcome.Result.Results, x => Assert.Null(x.Exception));
        return outcome;
    }
}
