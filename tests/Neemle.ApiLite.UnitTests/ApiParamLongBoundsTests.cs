using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-115: a long is never rounded to a double to be compared with its bound, so a value next to a bound of 2^53 or
// more is judged as sent. A whole-number bound is the integer the attribute's double holds, so a value equal to it is
// accepted also where the shortest round-trip digits of the refusal name a neighbour.
[Trait("Layer", "Unit")]
public sealed class ApiParamLongBoundsTests
{
    private const string Endpoints = """
        #nullable enable
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Longs
        {
            public sealed record Done(string Seen);

            [ApiController("longs")]
            public sealed class LongController
            {
                private static Task<Outcome<Done>> Saw(long? value) =>
                    Task.FromResult(Outcome<Done>.Ok(new Done("ran:" + value)));

                [Get("id")]
                public Task<Outcome<Done>> Id([ApiParam("i", Maximum = 9007199254740992)] long id) => Saw(id);

                [Get("range")]
                public Task<Outcome<Done>> Range(
                    [ApiParam("t", Maximum = 9007199254740992)] long? top,
                    [ApiParam("b", Minimum = -9007199254740992)] long? bottom) => Saw(top ?? bottom);

                [Get("written")]
                public Task<Outcome<Done>> Written([ApiParam("w", Maximum = 9007199254740993)] long? most) =>
                    Saw(most);

                [Get("power")]
                public Task<Outcome<Done>> Power(
                    [ApiParam("t", Maximum = 4611686018427387904.0)] long? top,
                    [ApiParam("b", Minimum = -4611686018427387904.0)] long? bottom) => Saw(top ?? bottom);

                [Get("ends")]
                public Task<Outcome<Done>> Ends(
                    [ApiParam("t", Maximum = long.MaxValue)] long? top,
                    [ApiParam("b", Minimum = long.MinValue)] long? bottom) => Saw(top ?? bottom);

                // Bounds decimal does not hold: beyond its range, and with more decimal places than it keeps.
                [Get("unheld")]
                public Task<Outcome<Done>> Unheld(
                    [ApiParam("h", Maximum = 1e30)] long? huge,
                    [ApiParam("s", Minimum = 1e-30)] long? small) => Saw(huge ?? small);

                // 2^57 and 2^58, whose shortest round-trip digits are not the number the double holds.
                [Get("p57")]
                public Task<Outcome<Done>> P57(
                    [ApiParam("t", Maximum = 144115188075855872)] long? top,
                    [ApiParam("b", Minimum = -144115188075855872)] long? bottom) => Saw(top ?? bottom);

                [Get("p58")]
                public Task<Outcome<Done>> P58(
                    [ApiParam("t", Maximum = 288230376151711744)] long? top,
                    [ApiParam("b", Minimum = -288230376151711744)] long? bottom,
                    [ApiParam("f", Minimum = 288230376151711744)] long? floor) => Saw(top ?? bottom ?? floor);

                [Get("sum")]
                public Task<Outcome<Done>> Sum([ApiParam("t", Maximum = 288230376151711744)] decimal? top) =>
                    Task.FromResult(Outcome<Done>.Ok(new Done("ran:" + top)));
            }
        }
        """;

    private const string Members = """
        using Neemle.ApiLite.Validation;
        namespace Probe;

        public sealed class Top { [Maximum(9007199254740992.0)] public long V { get; set; } }
        public sealed class Bottom { [Minimum(-9007199254740992.0)] public long? V { get; set; } }
        public sealed class Unsigned { [Maximum(9007199254740992.0)] public ulong V { get; set; } }
        public sealed class Money { [Maximum(9007199254740992.0)] public decimal V { get; set; } }
        public sealed class Top58 { [Maximum(288230376151711744.0)] public long V { get; set; } }
        public sealed class Bottom57 { [Minimum(-144115188075855872.0)] public long? V { get; set; } }
        public sealed class Unsigned57 { [Maximum(144115188075855872.0)] public ulong V { get; set; } }
        public sealed class Money58 { [Maximum(288230376151711744.0)] public decimal V { get; set; } }
        """;

    private static readonly Lazy<Assembly> Application = new(() => AsTypedFixture.Load(
        "LongBounds", Endpoints, new ApiGenerator(), new JsonCodecGenerator()));

    private static readonly Lazy<Assembly> Validators = new(() => AsTypedFixture.Load(
        "LongMembers", Members, new ValidationGenerator()));

    private static async Task<(int Status, string Text)> Get(string path, string query)
    {
        await using var services = EndpointRuntimeHarness.BaseServices(null).BuildServiceProvider();
        var endpoint = EndpointRuntimeHarness.Endpoints(Application.Value, services)
            .Single(e => e.RoutePattern.RawText == "/api/v1/longs/" + path);
        var answer = await EndpointRuntimeHarness.InvokeAsync(
            endpoint, services, new Dictionary<string, string>(),
            context => context.Request.QueryString = new QueryString(query));
        using var document = JsonDocument.Parse(answer.Text);
        var root = document.RootElement;
        var text = root.TryGetProperty("error", out var error) ? error : root.GetProperty("seen");
        return (answer.StatusCode, text.GetString()!);
    }

    [Theory(DisplayName = "[SEC][UC-026] a long beyond a bound of 2^53 or more is refused, however close to it")]
    [InlineData("id", "?id=9007199254740993", "id must be at most 9007199254740992")]
    [InlineData("range", "?top=9007199254740993", "top must be at most 9007199254740992")]
    [InlineData("range", "?bottom=-9007199254740993", "bottom must be at least -9007199254740992")]
    [InlineData("written", "?most=9007199254740993", "most must be at most 9007199254740992")]
    [InlineData("power", "?top=4611686018427388001", "top must be at most 4.611686018427388E+18")]
    [InlineData("power", "?bottom=-4611686018427388001", "bottom must be at least -4.611686018427388E+18")]
    [InlineData("unheld", "?small=0", "small must be at least 1E-30")]
    [InlineData("power", "?top=4611686018427387905", "top must be at most 4.611686018427388E+18")]
    [InlineData("power", "?top=4611686018427388000", "top must be at most 4.611686018427388E+18")]
    [InlineData("power", "?bottom=-4611686018427387905", "bottom must be at least -4.611686018427388E+18")]
    [InlineData("power", "?bottom=-4611686018427388000", "bottom must be at least -4.611686018427388E+18")]
    [InlineData("p57", "?top=144115188075855873", "top must be at most 1.4411518807585587E+17")]
    [InlineData("p57", "?bottom=-144115188075855873", "bottom must be at least -1.4411518807585587E+17")]
    [InlineData("p58", "?top=288230376151711745", "top must be at most 2.8823037615171174E+17")]
    [InlineData("p58", "?bottom=-288230376151711745", "bottom must be at least -2.8823037615171174E+17")]
    [InlineData("p58", "?floor=288230376151711743", "floor must be at least 2.8823037615171174E+17")]
    [InlineData("sum", "?top=288230376151711745", "top must be at most 2.8823037615171174E+17")]
    public async Task A_value_beyond_the_bound_is_refused(string path, string query, string message) =>
        Assert.Equal((400, message), await Get(path, query));

    [Theory(DisplayName = "[UC-026] a long at or inside its bound runs the action")]
    [InlineData("id", "?id=9007199254740992", "9007199254740992")]
    [InlineData("range", "?top=9007199254740992", "9007199254740992")]
    [InlineData("range", "?bottom=-9007199254740992", "-9007199254740992")]
    [InlineData("range", "", "")]
    [InlineData("power", "?top=4611686018427387904", "4611686018427387904")]
    [InlineData("power", "?bottom=-4611686018427387904", "-4611686018427387904")]
    [InlineData("p57", "?top=144115188075855872", "144115188075855872")]
    [InlineData("p57", "?bottom=-144115188075855872", "-144115188075855872")]
    [InlineData("p58", "?top=288230376151711744", "288230376151711744")]
    [InlineData("p58", "?bottom=-288230376151711744", "-288230376151711744")]
    [InlineData("p58", "?floor=288230376151711744", "288230376151711744")]
    [InlineData("sum", "?top=288230376151711744", "288230376151711744")]
    [InlineData("ends", "?top=9223372036854775807", "9223372036854775807")]
    [InlineData("ends", "?bottom=-9223372036854775808", "-9223372036854775808")]
    [InlineData("unheld", "?huge=9223372036854775807", "9223372036854775807")]
    [InlineData("unheld", "?small=1", "1")]
    public async Task A_value_inside_runs(string path, string query, string seen) =>
        Assert.Equal((200, "ran:" + seen), await Get(path, query));

    public static TheoryData<string, object, string> Beyond() => new()
    {
        { "Top", 9007199254740993L, "V must be at most 9007199254740992" },
        { "Bottom", -9007199254740993L, "V must be at least -9007199254740992" },
        { "Unsigned", 9007199254740993UL, "V must be at most 9007199254740992" },
        { "Money", 9007199254740992.0000000001m, "V must be at most 9007199254740992" },
        { "Top58", 288230376151711745L, "V must be at most 2.8823037615171174E+17" },
        { "Bottom57", -144115188075855873L, "V must be at least -1.4411518807585587E+17" },
        { "Unsigned57", 144115188075855873UL, "V must be at most 1.4411518807585587E+17" },
        { "Money58", 288230376151711744.0000000001m, "V must be at most 2.8823037615171174E+17" },
    };

    public static TheoryData<string, object> AtTheBound() => new()
    {
        { "Top58", 288230376151711744L },
        { "Bottom57", -144115188075855872L },
        { "Unsigned57", 144115188075855872UL },
        { "Money58", 288230376151711744m },
    };

    [Theory(DisplayName = "[SEC][UC-025] a long, ulong or decimal body member is compared with a double bound exactly")]
    [MemberData(nameof(Beyond))]
    public void A_body_member_beyond_the_bound_is_refused(string type, object value, string expected) =>
        Assert.Equal(expected, Validated(type, value));

    [Theory(DisplayName = "[UC-025] a body member equal to a double bound of 2^57 or 2^58 is accepted")]
    [MemberData(nameof(AtTheBound))]
    public void A_body_member_at_the_bound_is_accepted(string type, object value) =>
        Assert.Null(Validated(type, value));

    private static string? Validated(string type, object value)
    {
        var declared = Validators.Value.GetType("Probe." + type)!;
        var body = Activator.CreateInstance(declared)!;
        declared.GetProperty("V")!.SetValue(body, value);
        var validate = Validators.Value.GetType("Neemle.ApiLite.Validation.GeneratedValidation")!
            .GetMethod("Validate", [declared])!;

        return (string?)validate.Invoke(null, [body]);
    }
}
