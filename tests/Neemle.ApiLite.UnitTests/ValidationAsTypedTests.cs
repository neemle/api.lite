using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationAsTypedTests
{
    private const string Members = """
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public sealed class Sets { [OneOf("open", "closed")] public string? V { get; set; } }
        public sealed class Top { [Maximum(1.1)] public float V { get; set; } }
        public sealed class Under { [Maximum(1.1, Exclusive = true)] public float V { get; set; } }
        public sealed class Bottom { [Minimum(0.7)] public float? V { get; set; } }
        public sealed class Over { [Minimum(0.7, Exclusive = true)] public Optional<float> V { get; set; } }
        public sealed class Big { [Minimum(16777217)] public float V { get; set; } }
        public sealed class Wide { [Maximum(16777217.0)] public Clearable<float> V { get; set; } }
        public sealed class Huge { [Maximum(1e39)] public float V { get; set; } }
        public sealed class Shape { [Pattern("^a+$")] public string? V { get; set; } }
        public sealed class Held { [Pattern("^a+$")] public Optional<string> V { get; set; } }
        public sealed class Ordered { [Pattern("^a+$"), Required] public string V { get; set; } = ""; }
        """;

    private static readonly Lazy<Assembly> Validators = new(() =>
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("AsTypedMembers", Members, GeneratorCompileHarness.PlatformReferences()),
            new ValidationGenerator());
        Assert.Empty(run.Diagnostics);
        return GeneratorCompileHarness.EmitAndLoad(run);
    });

    private static string? Validate(string type, object? value)
    {
        var declared = Validators.Value.GetType("Probe." + type)!;
        var body = Activator.CreateInstance(declared)!;
        declared.GetProperty("V")!.SetValue(body, value);
        var validate = Validators.Value.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", [declared])!;
        return (string?)validate.Invoke(null, [body]);
    }

    public static TheoryData<string, object?, string?> Values()
    {
        const string set = "V must be one of: open, closed";
        const string format = "V is not in the expected format";
        return new()
        {
            { "Sets", "open", null },
            { "Sets", null, null },
            { "Sets", " open", set },
            { "Sets", "open ", set },
            { "Sets", "Open", set },
            { "Sets", "", set },
            { "Top", 1.1f, null },
            { "Top", MathF.BitIncrement(1.1f), "V must be at most 1.1" },
            { "Under", 1.1f, "V must be less than 1.1" },
            { "Under", MathF.BitDecrement(1.1f), null },
            { "Bottom", 0.7f, null },
            { "Bottom", null, null },
            { "Bottom", MathF.BitDecrement(0.7f), "V must be at least 0.7" },
            { "Over", Optional<float>.Of(0.7f), "V must be greater than 0.7" },
            { "Over", Optional<float>.Of(MathF.BitIncrement(0.7f)), null },
            { "Big", 16777217f, null },
            { "Big", 16777215f, "V must be at least 16777217" },
            { "Wide", Clearable<float>.Of(16777217f), null },
            { "Wide", Clearable<float>.Of(16777218f), "V must be at most 16777217" },
            { "Huge", float.MaxValue, null },
            { "Shape", "", format },
            { "Shape", "a", null },
            { "Shape", null, null },
            { "Held", Optional<string>.Absent, null },
            { "Held", Optional<string>.Of(null), null },
            { "Held", Optional<string>.Of(""), format },
            { "Ordered", "", format },
        };
    }

    [Theory(DisplayName = "[UC-025] a body value is judged as sent: exact sets, a value at its own bound, a pattern "
                          + "on the empty string")]
    [MemberData(nameof(Values))]
    public void A_member_is_judged_as_sent(string type, object? value, string? expected) =>
        Assert.Equal(expected, Validate(type, value));

    [Theory(DisplayName = "[UC-025] a query value at its own bound is inside it, in the type of the parameter")]
    [InlineData("single", "?f=1.1", new object[] { 1.1f })]
    [InlineData("exact", "?m=9.070368868759527", new object[] { "9.070368868759527" })]
    [InlineData("ratio", "?ratio=1.1", new object[] { 1.1 })]
    [InlineData("wide", "?w=3.4e38&n=0.000000000000000000000000001",
        new object[] { 3.4e38f, "0.000000000000000000000000001" })]
    public async Task A_value_at_the_bound_is_accepted(string path, string query, object[] bound) =>
        Assert.Equal(
            (200, "ran:" + string.Concat(
                bound.Select(v => " " + Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)))),
            await AsTypedFixture.Rest(path, query));

    [Theory(DisplayName = "[UC-025] a query value beyond its bound is refused")]
    [InlineData("single", "?f=1.1000001", "f must be at most 1.1")]
    [InlineData("single", "?f=1.0999999", "f must be at least 1.1")]
    [InlineData("exact", "?m=9.070368868759528", "m must be at most 9.070368868759527")]
    [InlineData("exact", "?m=9.070368868759526", "m must be at least 9.070368868759527")]
    [InlineData("wide", "?n=0", "n must be at least 1E-30")]
    public Task A_value_beyond_the_bound_is_refused(string path, string query, string message) =>
        AsTypedFixture.Refuses(AsTypedFixture.Rest(path, query), message);

    [Theory(DisplayName = "[UC-025] a date that writes its year, month and day is read")]
    [InlineData("2026-08-04")]
    [InlineData("2026-8-4")]
    [InlineData("2026/08/04")]
    [InlineData("2026.08.04")]
    [InlineData("8/4/2026")]
    [InlineData("8/4/26")]
    [InlineData("2026-08-04T10:00:00Z")]
    [InlineData("2026-08-04 10:00")]
    [InlineData("4 Aug 2026")]
    [InlineData("04-August-2026")]
    [InlineData("August 4, 2026")]
    [InlineData("Tue, 04 Aug 2026 10:00:00 GMT")]
    [InlineData("2026 Aug 4")]
    public void A_full_date_is_stated(string value)
    {
        Assert.True(ApiParamChecks.StatesDate(value));
        Assert.True(ApiParamChecks.IsFormat(value, "date-time"));
    }

    [Theory(DisplayName = "[SEC][UC-025] a text .NET would complete from the server's clock states no date")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("5/6")]
    [InlineData("10:30")]
    [InlineData("10:30:00.123")]
    [InlineData("May 6")]
    [InlineData("6 May")]
    [InlineData("May 6 10:30")]
    [InlineData("10:30 May 16")]
    [InlineData("5/6 10:30")]
    [InlineData("May 2026")]
    [InlineData("10:30:20.1234 5/6")]
    [InlineData("10:30 +0200 Dec 25")]
    [InlineData("May 6 -0800")]
    [InlineData("6 May -0800")]
    [InlineData("10:30:20.12 Dec 25")]
    [InlineData("10:30 -02 Dec 25")]
    public void A_partial_date_is_not_stated(string? value)
    {
        Assert.False(ApiParamChecks.StatesDate(value));
        Assert.False(ApiParamChecks.IsFormat(value, "date"));
        Assert.False(ApiParamChecks.IsFormat(value, "date-time"));
    }

    [Fact(DisplayName = "[SEC][UC-025] a text longer than 128 characters states no date")]
    public void A_very_long_text_is_no_date() =>
        Assert.False(ApiParamChecks.StatesDate("2026-08-04" + new string(' ', 120)));

    [Theory(DisplayName = "[SEC][UC-025] a format refuses a padded uuid and a date that does not exist")]
    [InlineData("uuid", " 7b3f2f0e-1111-4222-8333-444455556666")]
    [InlineData("uuid", "7b3f2f0e-1111-4222-8333-444455556666\t")]
    [InlineData("uuid", "7b3f2f0e-1111-4222-8333-444455556666\0")]
    [InlineData("date", " 2026-08-04")]
    [InlineData("date-time", "2026-08-04T10:00:00Z ")]
    [InlineData("date", "2026-02-30")]
    [InlineData("date-time", "2026-02-30T10:00:00Z")]
    public void A_format_judges_the_text_as_sent(string format, string value) =>
        Assert.False(ApiParamChecks.IsFormat(value, format));

    [Fact(DisplayName = "[UC-025] the MCP date reader refuses a partial date and reads a full one")]
    public void The_mcp_date_reader()
    {
        Assert.False(McpArgs.TryDate(McpDocuments.Of("\"10:30\""), "a", out _, out var error));
        Assert.StartsWith("a is not a date: \"10:30\"", error, Ordinal);
        Assert.True(McpArgs.TryDate(McpDocuments.Of("\"2026-08-04\""), "a", out var value, out _));
        Assert.Equal(new DateTime(2026, 8, 4), value);
    }

    [Theory(DisplayName = "[SEC][UC-025] a text is padded when white space or a NUL stands at either end")]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("5", false)]
    [InlineData("a b", false)]
    [InlineData(" 5", true)]
    [InlineData("5 ", true)]
    [InlineData("\t5", true)]
    [InlineData("5\0", true)]
    public void Padding_is_seen_at_both_ends(string? value, bool padded) =>
        Assert.Equal(padded, ApiParamChecks.IsPadded(value));

    [Fact(DisplayName = "[SEC][UC-025] no MCP argument reader takes a padded number or UUID")]
    public void The_mcp_readers_take_no_padding()
    {
        var id = McpDocuments.Of("\" 7b3f2f0e-1111-4222-8333-444455556666\"");
        Assert.Null(McpArgs.GidN(id, "a"));
        Assert.Equal(Guid.Empty, McpArgs.Gid(id, "a"));
        Assert.False(McpArgs.TryGuid(id, "a", out _, out _));
        Assert.False(McpArgs.TryClearableGuid(id, "a", out _, out _));
        Assert.False(McpArgs.TryRefArg(id, "a", out _, out _));
        Assert.False(McpArgs.TryReadable(id, "a", "uuid", out _));
        Assert.False(McpArgs.TryGuidSet(
            McpDocuments.Of("[\"7b3f2f0e-1111-4222-8333-444455556666\\n\"]"), "a", out _, out _));

        var number = McpDocuments.Of("\"5 \"");
        Assert.Null(McpArgs.IntN(number, "a"));
        Assert.Null(McpArgs.DblN(number, "a"));
        Assert.False(McpArgs.TryReadable(number, "a", "integer", out _));
        Assert.False(McpArgs.TryReadable(number, "a", "number", out _));
        int? target = null;
        Assert.False(McpArgs.TryClearableInt(number, "a", ref target, out _));
        Assert.False(McpArgs.TryClearableInteger(number, "a", out _, out _));
    }

    [Fact(DisplayName = "[UC-025] a set argument keeps its elements as sent")]
    public void A_set_argument_is_not_trimmed()
    {
        Assert.True(McpArgs.TryStrSet(McpDocuments.Of("[\" open \",\"a\\t\"]"), "a", out var values, out _));
        Assert.Equal(new[] { " open ", "a\t" }, values!);
    }

    [Theory(DisplayName = "[UC-009] the tool of an endpoint refuses with the endpoint's text")]
    [InlineData("t.set", """{"mode":" open "}""", "mode must be one of: open, closed")]
    [InlineData("t.one", """{"tag":["c"]}""", "tag must be one of: a, b")]
    [InlineData("t.lengths", """{"tag":["ab","abcd"]}""", "tag must be at most 3 characters")]
    [InlineData("t.count", """{"count":5}""", "count must be at most 4")]
    public Task The_tool_checks_the_argument(string tool, string arguments, string message) =>
        AsTypedFixture.Refuses(AsTypedFixture.Tool(tool, arguments), message);

    [Fact(DisplayName = "[UC-009] Single alone holds a tool's array to one element")]
    public async Task Single_alone_is_checked()
    {
        await AsTypedFixture.Refuses(
            AsTypedFixture.Tool("t.only", """{"tag":["x","y"]}"""), ApiParams.Repeated("tag"));
        Assert.Equal((false, "ran:x"), await AsTypedFixture.Tool("t.only", """{"tag":["x"]}"""));
        Assert.Equal((false, "ran:"), await AsTypedFixture.Tool("t.only", "{}"));
    }

    [Fact(DisplayName = "[UC-009] no check is written for a tool with no verb, for a parameter no query binds, or for "
                        + "Single on a parameter that takes one value")]
    public void No_check_where_the_endpoint_has_none()
    {
        const string source = """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Neemle.ApiLite;
            namespace Probe
            {
                public sealed record Done(string Seen);
                public static class DoneView { public static string Render(Done done) => done.Seen; }

                [ApiController("p")]
                public sealed class Things
                {
                    [McpTool("p.tool", Description = "d", Mask = "m", View = typeof(DoneView))]
                    public Task<Outcome<Done>> ToolOnly([ApiParam("x", MaxLength = 3)] string value) => null!;

                    [Get("list")]
                    [McpTool("p.list", Description = "d", Mask = "m", View = typeof(DoneView))]
                    public Task<Outcome<Done>> Listed(
                        [ApiParam("x", MaxLength = 3)] IReadOnlyList<System.Guid> value) => null!;

                    [Get("one")]
                    [McpTool("p.one", Description = "d", Mask = "m", View = typeof(DoneView))]
                    public Task<Outcome<Done>> Scalar([ApiParam("", Single = true)] string value) => null!;
                }

                [McpToolHost]
                public partial class Host : McpHost;
            }
            """;

        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("NoChecks", source, GeneratorCompileHarness.PlatformReferences()),
            new McpToolGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);

        var generated = string.Concat(run.Output.SyntaxTrees.Skip(1).Select(tree => tree.ToString()));
        Assert.Contains("p.tool", generated, Ordinal);
        Assert.DoesNotContain("__cv_value", generated, Ordinal);
        Assert.DoesNotContain("?.Count", generated, Ordinal);
    }
}
