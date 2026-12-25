using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

// APIL-122: a constraint a body member states by a validation attribute and by [ApiParam].
[Trait("Layer", "Unit")]
public sealed class ValidationApiParamConflictTests
{
    private static GeneratorCompileHarness.Outcome Run(string source, params IIncrementalGenerator[] generators) =>
        GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Twins", "#nullable enable\nusing System.Threading.Tasks;\nusing Neemle.ApiLite;\n"
                + "using Neemle.ApiLite.Validation;\nnamespace Probe;\n" + source,
                GeneratorCompileHarness.PlatformReferences()),
            generators);

    private static string[] Ids(GeneratorCompileHarness.Outcome run) =>
        [.. run.Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal)];

    private static string[] Reported(string member) =>
        Ids(Run("public sealed record Body(" + member + ");", new ValidationGenerator()));

    [Theory(DisplayName = "[UC-026] the same value twice is a warning, two values are an error")]
    [InlineData("""[property: Minimum(5), ApiParam("d", Minimum = 5.0)] int V""", "APILITE048")]
    [InlineData("""[property: Minimum(5), ApiParam("d", Minimum = 6)] int V""", "APILITE047")]
    [InlineData("""[property: Minimum(5, Exclusive = true), ApiParam("d", Minimum = 5)] int V""", "APILITE047")]
    [InlineData("""[property: Maximum(1.5), ApiParam("d", Maximum = 1.5)] double V""", "APILITE048")]
    [InlineData("""[property: Maximum(1.5), ApiParam("d", Maximum = 2.5)] double V""", "APILITE047")]
    [InlineData("""[property: Maximum(5), ApiParam("d", Maximum = 1e40)] double V""", "APILITE047")]
    [InlineData("""[property: Maximum(1e40), ApiParam("d", Maximum = 1e40)] double V""", "APILITE048")]
    [InlineData(
        """[property: Minimum(9007199254740993), ApiParam("d", Minimum = 9007199254740992.0)] long V""",
        "APILITE047")]
    [InlineData("""[property: Minimum(5), ApiParam("d", Minimum = 5.5)] int V""", "APILITE047")]
    [InlineData("""[property: Maximum(5), ApiParam("d", Maximum = double.PositiveInfinity)] double V""", "APILITE047")]
    [InlineData("""[property: MinLength(2), ApiParam("d", MinLength = 2)] string V""", "APILITE048")]
    [InlineData("""[property: MinLength(2), ApiParam("d", MinLength = 3)] string V""", "APILITE047")]
    [InlineData("""[property: MaxLength(9), ApiParam("d", MaxLength = 9)] Optional<string> V""", "APILITE048")]
    [InlineData("""[property: MaxLength(9), ApiParam("d", MaxLength = 8)] string V""", "APILITE047")]
    [InlineData(
        """[property: OneOf("a", "b"), ApiParam("d", Values = new[] { "b", "a", "a" })] string V""", "APILITE048")]
    [InlineData("""[property: OneOf("a", "b"), ApiParam("d", Values = new[] { "A", "b" })] string V""", "APILITE047")]
    [InlineData("""[property: OneOf("a"), ApiParam("d", Values = new[] { " a" })] string V""", "APILITE047")]
    [InlineData("""[property: Email, ApiParam("d", Format = "email")] string V""", "APILITE048")]
    [InlineData("""[property: Email, ApiParam("d", Format = "uuid")] string V""", "APILITE047")]
    [InlineData("""[property: Url, ApiParam("d", Format = "uri")] string V""", "APILITE048")]
    public void A_twin_is_reported(string member, string id) => Assert.Equal([id], Reported(member));

    [Theory(DisplayName = "[UC-026] one side only, and a description alone, are silent")]
    [InlineData("""[property: ApiParam("d", Minimum = 5)] int V""")]
    [InlineData("""[property: Minimum(5), ApiParam("d")] int V""")]
    [InlineData("""[property: Minimum(5)] int V""")]
    [InlineData("""[property: Pattern("a"), ApiParam("d", MaxLength = 3)] string V""")]
    [InlineData("""[property: MaxLength(3), ApiParam("d", Format = "email")] string V""")]
    public void No_twin_no_report(string member) => Assert.Empty(Reported(member));

    [Fact(DisplayName = "[UC-026] a set read from an enum is compared by its member names, and the report stands at "
                        + "the property")]
    public void Values_from_and_location()
    {
        var run = Run(
            """
            public enum Phase { open, closed }
            public sealed record Body(
                [property: OneOf("closed", "open"), ApiParam("d", ValuesFrom = typeof(Phase))] string V);
            public sealed class Box
            {
                [Maximum(3), ApiParam("d", Maximum = 4)] public int N { get; set; }
            }
            """,
            new ValidationGenerator());

        Assert.Equal(["APILITE047", "APILITE048"], Ids(run));
        Assert.All(run.Diagnostics, d => Assert.NotEqual(Location.None, d.Location));
    }

    [Theory(DisplayName = "[UC-026] rules of one keyword are equal only if all are, and a set read from an enum can "
                          + "differ from [OneOf]")]
    [InlineData(
        """
        public class Wider { [Maximum(5)] public virtual int N { get; set; } }
        public sealed class Body : Wider
        {
            [Maximum(3), ApiParam("d", Maximum = 3)] public override int N { get; set; }
        }
        """)]
    [InlineData(
        """
        public enum Phase { open, closed }
        public sealed record Body([property: OneOf("open"), ApiParam("d", ValuesFrom = typeof(Phase))] string V);
        """)]
    public void One_differing_statement_is_an_error(string source)
    {
        var ids = Ids(Run(source, new ValidationGenerator()));

        Assert.Contains("APILITE047", ids);
        Assert.DoesNotContain("APILITE048", ids);
    }

    private const string Shop = """
        public sealed record Done(string Seen);
        public static class DoneView { public static string Render(Done done) => done.Seen; }
        public sealed record Order([property: Maximum(10), ApiParam("", Maximum = 10)] int Count);
        [ApiController("orders")]
        public sealed class Orders
        {
            [Post("one")]
            [McpTool("order.put", Description = "put", Mask = "Refused", View = typeof(DoneView))]
            public Task<Outcome<Done>> Put(Order body) => Task.FromResult(Outcome<Done>.Ok(new Done("kept")));
        }
        [McpToolHost]
        public partial class ShopHost : McpHost;
        """;

    [Fact(DisplayName = "[UC-026] a tool accepts a constraint the validator states, publishes and checks the "
                        + "attribute's value and no hint")]
    public async Task A_twinned_constraint_on_a_tool()
    {
        var run = Run(Shop, new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator());

        Assert.Equal(["APILITE048"], Ids(run));
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        var catalogue = (IReadOnlyList<McpToolSpec>)assembly.GetType("Probe.ShopHost")!
            .GetMethod("GeneratedCatalogue", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!;
        var listed = McpToolsListJson.Render(catalogue, new Dictionary<string, string>(StringComparer.Ordinal));
        Assert.Contains("\"count\":{\"type\":\"integer\",\"maximum\":10}", listed, Ordinal);
        var order = assembly.GetType("Probe.Order")!;
        var validate = assembly.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", [order])!;
        Assert.Equal("Count must be at most 10", validate.Invoke(null, [Activator.CreateInstance(order, 11)]));

        RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        Task<(bool Refused, string Text)> Put(string arguments) =>
            AsTypedFixture.Call(assembly, "Probe.ShopHost", "order.put", arguments);
        Assert.Equal((true, "Count must be at most 10"), await Put("""{"count":11}"""));
        Assert.Equal((false, "kept"), await Put("""{"count":10}"""));
    }

    [Theory(DisplayName = "[UC-026] a tool still refuses a constraint with no twin, and one whose validator it does not "
                          + "call")]
    [InlineData("""public sealed record Order([property: ApiParam("d", Maximum = 10)] int Count);""")]
    [InlineData(
        """
        public sealed record Order([property: Maximum(10), ApiParam("d", Maximum = 10)] int Count)
        {
            [MaxLength(1)] public string? Extra { get; set; }
        }
        """)]
    public void Without_a_called_twin_the_tool_refuses(string body)
    {
        var source = Shop.Replace(
            """public sealed record Order([property: Maximum(10), ApiParam("", Maximum = 10)] int Count);""", body,
            Ordinal);

        Assert.Contains("APILITE007", Ids(Run(source, new McpToolGenerator(), new ValidationGenerator())));
    }

    private const string Rest = """
        public class Base
        {
            [ApiParam("d", MaxLength = 3)] public string? Inherited { get; set; }
            [ApiParam("d", Maximum = 5)] public virtual int Checked { get; set; }
        }
        public sealed class Body : Base
        {
            [ApiParam("d", Maximum = 3)] public int Loose { get; set; }
            [ApiParam("only words")] public int Told { get; set; }
            [Maximum(3), ApiParam("d", Maximum = 3)] public int Twinned { get; set; }
            [Maximum(5)] public override int Checked { get; set; }
        }
        [ApiController("rest")]
        public sealed class Actions
        {
            [Post("one")]
            public Task<Outcome<string>> One(Body body) => null!;
            [Post("two/{id}")]
            public Task<Outcome<string>> Two(string id, Body? body) => null!;
            [Post("three/{id}")]
            public Task<Outcome<string>> Three(string id, Point? point) => null!;
        }
        public record struct Point([property: ApiParam("d", Maximum = 1)] int X);
        """;

    private static int Unread(string source) =>
        Run(source, new ApiGenerator()).Diagnostics.Count(d => d.Id == "APILITE014");

    [Fact(DisplayName = "[SEC][UC-026] with no MCP host, a REST body constraint that nothing checks is an error")]
    public void A_rest_body_constraint_without_a_twin()
    {
        Assert.Equal(3, Unread(Rest));
        Assert.Equal(0, Unread(Rest + "\n[McpToolHost] public partial class Host : McpHost;"));
    }
}
