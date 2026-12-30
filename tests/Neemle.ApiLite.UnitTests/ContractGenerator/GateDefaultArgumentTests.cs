using System.Globalization;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class GateDefaultArgumentTests
{
    private const string Id = "APILITE065";

    private const string Extra = """
        [assembly: ApiLiteGate(typeof(LinedAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(FiledAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantKeyed))]
        [assembly: ApiLiteGate(typeof(LevelledAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(RolesAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]
        [assembly: ApiLiteGate(typeof(SecondAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantKeyed))]
        [assembly: ApiLiteGate(typeof(ShiftedAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantKeyed))]
        [assembly: ApiLiteGate(typeof(ListedAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]

        """;

    private const string Attributes = """
        public sealed class LinedAttribute(
            [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) : Attribute
        {
            public int Line { get; } = line;
        }

        public sealed class FiledAttribute : Attribute
        {
            public FiledAttribute(string key) { }
            public FiledAttribute(
                [System.Runtime.CompilerServices.CallerFilePath] string path = "",
                [System.Runtime.CompilerServices.CallerMemberName] string member = "") { }
        }

        public sealed class LevelledAttribute(int level = 3) : Attribute { public int Level { get; } = level; }

        public sealed class RolesAttribute(params string[] roles) : Attribute
        {
            public int Count { get; } = roles.Length;
        }

        public sealed class SecondAttribute : Attribute
        {
            public SecondAttribute(string key) { }
            public SecondAttribute(string key, string second = "s", bool strict = false) { }
        }

        public sealed class ShiftedAttribute : Attribute
        {
            public ShiftedAttribute(string only) { }
            public ShiftedAttribute(int extra = 0, string key = "") { }
        }

        public sealed class ListedAttribute : Attribute
        {
            public ListedAttribute(string[]? names = null) { }
        }

        """;

    private static string Tool(string gate) =>
        "public class A { [Authorize] [McpTool(\"g.t\")] " + gate + " public Task Run(Guid tenantId) => "
        + "Task.CompletedTask; }";

    private static string[] Dropped(string gate)
    {
        var run = GeneratorCompileHarness.Run(
            Compile(Source(Attributes + Tool(gate), Extra)), new RegistrationGenerator(), new ApiGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
        return
        [
            .. run.Diagnostics.Where(d => d.Id == Id).Select(d => d.GetMessage(CultureInfo.InvariantCulture)),
        ];
    }

    [Theory(DisplayName = "[APIL-199] APILITE065 is quiet for caller information, an optional argument at its "
        + "default and an empty params array")]
    [InlineData("[Lined]")]
    [InlineData("[Filed]")]
    [InlineData("[Levelled]")]
    [InlineData("[Levelled(3)]")]
    [InlineData("[Roles]")]
    [InlineData("[Second(\"a\")]")]
    [InlineData("[Second(\"a\", \"s\")]")]
    [InlineData("[Shifted]")]
    [InlineData("[Listed]")]
    public void An_argument_that_carries_nothing_is_not_reported(string gate) => Assert.Empty(Dropped(gate));

    [Theory(DisplayName = "[SEC][APIL-199] APILITE065 refuses an optional argument off its default, a filled params "
        + "array and a string that is not the first argument")]
    [InlineData("[Levelled(4)]", "Levelled")]
    [InlineData("[Roles(\"a\")]", "Roles")]
    [InlineData("[Second(\"a\", \"other\")]", "Second")]
    [InlineData("[Second(\"a\", strict: true)]", "Second")]
    [InlineData("[Shifted(key: \"a\")]", "Shifted")]
    [InlineData("[Roles(null)]", "Roles")]
    [InlineData("[Listed(new[] { \"a\" })]", "Listed")]
    public void An_argument_that_carries_something_is_refused(string gate, string name) =>
        Assert.Equal(
            [
                $"A.Run: an argument of [{name}] never reaches the gate method: a gate passes one string constructor "
                + "argument and nothing else",
            ],
            Dropped(gate));

    private static readonly GeneratorCompileHarness.Uncompilable WrongArgument = new(
        "the rows pass a gate argument of the wrong type",
        "CS1503 Argument 1: cannot convert from 'string' to 'int'",
        "CS1503 Argument 1: cannot convert from 'double' to 'string'");

    [Theory(DisplayName = "[APIL-199] an argument the compiler refuses does not stop the generator")]
    [InlineData("[Levelled(\"x\")]")]
    [InlineData("[Second(1.5)]")]
    public void An_argument_the_compiler_refuses_is_left_to_the_compiler(string gate)
    {
        var source = Source(Attributes + Tool(gate), Extra);
        var compilation = GeneratorCompileHarness.Compile(
            "Gates", [GeneratorCompileHarness.Parse(source)], References, doesNotCompile: WrongArgument);

        var run = GeneratorCompileHarness.Run(compilation, new RegistrationGenerator(), new ApiGenerator());

        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
    }

    [Fact(DisplayName = "[APIL-199] a referenced controller's dropped argument is left to the library that generates "
        + "its endpoint")]
    public void A_dropped_argument_of_a_referenced_action_is_the_librarys_own_error()
    {
        const string gate = """
            [assembly: ApiLiteGate(typeof(LevelAttribute), Model = "tenantId", Method = "TenantOwner")]

            public sealed class LevelAttribute(int level = 3) : Attribute { public int Level { get; } = level; }

            """;
        var library = AccessRows.Named(
            "Lib", gate + AccessRows.Controller + "public class Api { " + AccessRows.Route + "[Level(4)] public "
            + AccessRows.ById + " }");
        const string host = """
            [assembly: ApiLiteGate(typeof(LevelAttribute), Model = "tenantId", Method = "TenantOwner")]

            """;

        Assert.Empty(AccessRows.Messages(AccessRows.Plain(host, library), Id));
    }

    [Theory(DisplayName = "[SEC][APIL-199] a gate written bare with a caller-information or default argument is "
        + "asked")]
    [InlineData("[Lined]", "TenantOwner")]
    [InlineData("[Levelled]", "TenantOwner")]
    public void A_bare_gate_with_an_optional_argument_is_asked(string gate, string asked)
    {
        var classes = "public class A { [Authorize] [McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = "
            + "\"tenantId\")] [McpTool(\"g.t\", Description = \"d\", Mask = \"m\", " + ModelMcpRun.Tool + ")] " + gate
            + " public Task<Outcome<Thing>> Run(Guid tenantId) => Act.Run(); }";

        var built = ModelMcpRun.Compile(
            ModelMcpRun.Source(classes, ModelMcpHosts.Models + Extra, ModelMcpHosts.Types + Attributes));

        Assert.Empty(ModelMcpRun.Ids(built));
        Assert.Contains(asked, ModelMcpRun.Wrapper(built, "g.t"), StringComparison.Ordinal);
    }
}
