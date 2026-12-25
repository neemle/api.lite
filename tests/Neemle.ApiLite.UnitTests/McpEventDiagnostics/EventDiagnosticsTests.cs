using System.Text.Json;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EventDeclarationFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventDiagnosticsTests
{
    private static Diagnostic[] Reported(GeneratorCompileHarness.Outcome run) =>
    [
        .. run.Diagnostics.Where(d => d.Id is "APILITE052" or "APILITE053" or "APILITE068"),
    ];

    private static string Declaration(string type, string name, string access = "[Authorize]") =>
        $"[McpEvent({name})] {access} public sealed record {type}(string Id);\n";

    private static string Literal(string text) =>
        "\"" + string.Concat(text.Select(c => "\\u" + ((int)c).ToString("x4"))) + "\"";

    [Theory(DisplayName = "[SEC][UC-045] [APIL-166 AC1] two types with one name, or names that differ in case only, "
                          + "are APILITE052 naming both types and the name")]
    [InlineData("orders", "orders")]
    [InlineData("Orders", "orders")]
    public void One_name_twice(string first, string second)
    {
        var run = Run(Declaration("A", Literal(first)) + Declaration("B", Literal(second)));

        var reported = Assert.Single(Reported(run));
        Assert.Equal("APILITE052", reported.Id);
        Assert.Contains("Ev.A, Ev.B: each declares the event type '" + first + "'", reported.GetMessage(),
            StringComparison.Ordinal);
        Assert.True(reported.Location.IsInSource);
        Assert.True(Assert.Single(reported.AdditionalLocations).IsInSource);
    }

    [Fact(DisplayName = "[UC-045] [APIL-166 AC1] distinct names report nothing")]
    public void Distinct_names() =>
        Assert.Empty(Reported(Run(Declaration("A", "\"orders\"") + Declaration("B", "\"invoices\""))));

    [Theory(DisplayName = "[SEC][UC-045] [APIL-166 AC1] a name declared here and in a referenced assembly is one "
                          + "report, with a place only for what is in this source")]
    [InlineData(false)]
    [InlineData(true)]
    public void Across_assemblies(bool compilationReference)
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        var library = GeneratorCompileHarness.Compile(
            "EventNames",
            "namespace Lib { [Neemle.ApiLite.McpEvent(\"ORDERS\"), Neemle.ApiLite.Authorize] "
            + "public sealed record Ordered(string Id); }",
            references);

        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "EventApp", Head + Declaration("A", "\"orders\""),
                [
                    .. references,
                    compilationReference
                        ? library.ToMetadataReference()
                        : GeneratorCompileHarness.ImageReference(library),
                ]),
            new RegistrationGenerator());

        var reported = Assert.Single(Reported(run));
        Assert.Equal("APILITE052", reported.Id);
        Assert.Contains("Lib.Ordered", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("Ev.A", reported.GetMessage(), StringComparison.Ordinal);
        Assert.Single(
            new[] { reported.Location, Assert.Single(reported.AdditionalLocations) }, x => x.IsInSource);
    }

    [Fact(DisplayName = "[UC-045] [APIL-166] a literal property of a record in a referenced compilation is published "
                        + "without a constant, and the generator does not fail")]
    public void A_literal_in_a_referenced_compilation()
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        var library = GeneratorCompileHarness.Compile(
            "EventLiterals",
            "namespace Lib { [Neemle.ApiLite.McpEvent(\"a\"), Neemle.ApiLite.Authorize] "
            + "public sealed record A(string Id) { public string Kind => \"a\"; } }",
            references);

        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("EventApp", Head, [.. references, library.ToMetadataReference()]),
            new RegistrationGenerator());

        using var payload = JsonDocument.Parse(Assert.Single(Declared(run))[4]);
        Assert.Equal(
            """{"type":"string"}""", payload.RootElement.GetProperty("properties").GetProperty("kind").GetRawText());
    }

    public static TheoryData<string, string> Pairs => new()
    {
        { "orders", "orders" },
        { "orders", "Orders" },
        { "ORDERS.created", "orders.CREATED" },
        { "\u00e4rger", "\u00c4RGER" },
        { "\u03c3", "\u03a3" },
        { "cafe", "caf\u00e9" },
        { "caf\u00e9", "cafe\u0301" },
        { " orders", "orders" },
        { "orders ", "orders" },
        { "ord\u00aders", "orders" },
        { new string('a', 129), new string('A', 129) },
        { new string('a', 129), new string('a', 128) },
        { "stra\u00dfe", "STRASSE" },
        { "\u0131", "I" },
    };

    [Theory(DisplayName = "[SEC][UC-045] [APIL-166 AC2] the build calls two names one exactly when "
                          + "McpEventNames.Comparer does")]
    [MemberData(nameof(Pairs))]
    public void Parity_with_the_runtime(string first, string second)
    {
        var run = Run(Declaration("A", Literal(first)) + Declaration("B", Literal(second)));

        Assert.Equal(
            McpEventNames.Comparer.Equals(first, second), Reported(run).Any(d => d.Id == "APILITE052"));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-166 AC3] a type with no access is APILITE053 naming it, and one with "
                          + "an access is not")]
    [InlineData("", 1)]
    [InlineData("[Authorize]", 0)]
    [InlineData("[RequirePermission(\"p\")]", 0)]
    public void The_access(string access, int reports)
    {
        var reported = Reported(Run(Declaration("A", "\"a\"", access)));

        Assert.Equal(reports, reported.Length);
        Assert.All(reported, d => Assert.Equal(
            ("APILITE053", "Ev.A: the event type declares no access; put [Authorize] or [RequirePermission] on the "
                + "type"),
            (d.Id, d.GetMessage())));
    }

    // The library's own [Authorize] takes no argument, so the one that does is a stand-in under its name.
    private const string ArgumentStubs = """
        namespace Neemle.ApiLite
        {
            public class McpHost { }
            public sealed class McpToolHostAttribute : System.Attribute { }
            // The assemblies that are scanned for events are found by this attribute's one.
            public sealed class McpToolAttribute : System.Attribute { }
            public sealed class McpEventAttribute : System.Attribute { public McpEventAttribute(string name) { } }
            public sealed class AuthorizeAttribute : System.Attribute
            {
                public AuthorizeAttribute(string policy) { }
            }
        }

        [Neemle.ApiLite.McpToolHost] public partial class Host : Neemle.ApiLite.McpHost;
        [Neemle.ApiLite.McpEvent("a"), Neemle.ApiLite.Authorize("x")] public sealed record A(string Id);
        """;

    [Fact(DisplayName = "[SEC][UC-045] [APIL-166 AC3] an [Authorize] that carries an argument is APILITE053")]
    public void An_authorize_with_an_argument()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "EventArgument", ArgumentStubs, GeneratorCompileHarness.FrameworkReferences()),
            new RegistrationGenerator());

        var reported = Assert.Single(Reported(run));
        Assert.Equal("APILITE053", reported.Id);
        Assert.StartsWith("A: the event type declares no access", reported.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[UC-045] [APIL-166 AC4] a record the walk cannot describe is APILITE068 naming the type, "
                          + "the schema and the reason")]
    [InlineData("[McpEvent(\"a\")] [Authorize] public sealed record A(object Blob);", "payload",
        "'blob' is object, which is not a type this generator can express")]
    [InlineData("[McpEvent(\"a\", Arguments = typeof(int[]))] [Authorize] public sealed record A(string Id);",
        "arguments", "'int[]' is not a class or a record")]
    [InlineData("public sealed class Empty; [McpEvent(\"a\", Arguments = typeof(Empty))] [Authorize] "
        + "public sealed record A(string Id);", "arguments", "has no serializable public properties")]
    public void The_schema(string declarations, string which, string reason)
    {
        var reported = Assert.Single(Reported(Run(declarations)));

        Assert.Equal("APILITE068", reported.Id);
        Assert.StartsWith(
            "Ev.A: no " + which + " schema of the event type can be derived: ", reported.GetMessage(),
            StringComparison.Ordinal);
        Assert.Contains(reason, reported.GetMessage(), StringComparison.Ordinal);
    }
}
