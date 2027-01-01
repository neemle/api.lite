using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;
using static Neemle.ApiLite.Tests.OperationCallFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Qa237Probes(ITestOutputHelper output)
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Source = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Tests;

        [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(Shop.Tenants), Reach = nameof(Shop.Tenants.CanAccess))]

        namespace Shop
        {
            public sealed class Tenants
            {
                public Task<bool> CanAccess(Guid caller, Guid id) => Task.FromResult(false);
            }

            public enum Color { Red, DarkGreen }

            public sealed record Child(string? Name, int? Count);

            public sealed record Page<T>(IReadOnlyList<T> Items, long Total);

            public sealed record Rich(
                long Big, ulong Unsigned, decimal Money, double Ratio, float Single, DateTime Local,
                DateTimeOffset Offset, DateOnly Day, TimeOnly Time, TimeSpan Span, Color Color, Guid Id,
                Dictionary<string, int> Map, List<Child> Children, Child? Missing, int[] Numbers,
                string Text, int? Maybe, bool Flag);

            public sealed class Exploding
            {
                public int Number
                {
                    get => throw new OperationUniqueViolation();
                    set { }
                }
            }

            public static class Held
            {
                public static readonly Rich Value = new(
                    long.MinValue, ulong.MaxValue, 79228162514264337593543950335m, 0.1 + 0.2, 1.1f,
                    new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified).AddTicks(1234567),
                    new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromHours(-5.5)), new DateOnly(1, 1, 1),
                    new TimeOnly(23, 59, 59, 999), TimeSpan.FromTicks(-987654321012), Color.DarkGreen,
                    new Guid("abcdefab-cdef-abcd-efab-cdefabcdefab"),
                    new Dictionary<string, int> { ["Zeta Key"] = 1, ["€\"<"] = 2 },
                    new List<Child> { new(null, null), new("😀\u0000\u001f</script>&'+", 0) }, null,
                    new[] { int.MinValue, 0 }, "line\u2028sep\u2029 \\ \" é 中", null, false);
            }

            [ApiController("wide")]
            public sealed class WideController
            {
                [Grpc] [Get("rich")] public Task<Outcome<Rich>> GetRich() => OperationScript.Current.Answer(Held.Value);

                [Grpc] [Get("list")]
                public Task<Outcome<IReadOnlyList<Rich>>> Listed() =>
                    OperationScript.Current.Answer<IReadOnlyList<Rich>>(new[] { Held.Value, Held.Value });

                [Grpc] [Get("map")]
                public Task<Outcome<Dictionary<string, Child>>> Mapped() =>
                    OperationScript.Current.Answer(new Dictionary<string, Child> { ["A b"] = new("x", 1) });

                [Grpc] [Get("page")]
                public Task<Outcome<Page<Child>>> Paged() =>
                    OperationScript.Current.Answer(new Page<Child>(new[] { new Child("p", null) }, 7));

                [Grpc] [Get("maybe")]
                public Task<Outcome<int?>> Maybe() => OperationScript.Current.Answer<int?>(null);

                [Grpc] [Get("text")]
                public Task<Outcome<string?>> Words() => OperationScript.Current.Answer<string?>(null);

                [Grpc] [Get("color")]
                public Task<Outcome<Color>> Enumerated() => OperationScript.Current.Answer(Color.DarkGreen);

                [Grpc] [Get("empty")]
                public Task<Outcome<Rich[]>> Nothing() => OperationScript.Current.Answer(Array.Empty<Rich>());

                [Grpc] [Get("boom")]
                public Task<Outcome<Exploding>> Boom() => OperationScript.Current.Answer(new Exploding());
            }

            [ApiController("faulty")]
            public sealed class FaultyController
            {
                public FaultyController(OperationScript script)
                {
                    script.Log.Add("controller");
                    if (script.Thrown is { } thrown && thrown.Message == "ctor") throw thrown;
                    if (script.Thrown is OperationUniqueViolation && script.Error is not null) throw script.Thrown;
                }

                [Grpc] [Authorize] [Get("one")]
                public Task<Outcome<int>> One() => OperationScript.Current.Answer(1);
            }

            [ApiController("slow")]
            public sealed class SlowController
            {
                [Grpc] [Get("wait")]
                public async Task<Outcome<int>> Wait(CancellationToken ct)
                {
                    OperationScript.Current.Token = ct;
                    await Task.Delay(TimeSpan.FromSeconds(30), ct);
                    return Outcome<int>.Ok(1);
                }

                [Grpc] [Get("hold")]
                public Task<Outcome<int>> Hold(CancellationToken ct)
                {
                    OperationScript.Current.Token = ct;
                    return OperationScript.Current.Answer(1);
                }
            }

            [ApiController("many")]
            public sealed class ManyController
            {
                [Grpc] [Authorize] [Get("open")] [Put("{tenantId}/open")]
                public Task<Outcome<int>> SecondVerbHooked() => OperationScript.Current.Answer(1);

                [Grpc] [Authorize] [Get("{tenantId}/first")] [Put("first")]
                public Task<Outcome<int>> FirstVerbHooked() => OperationScript.Current.Answer(1);
            }

            [Authorize]
            [ApiController("classwide")]
            public sealed class ClassController
            {
                [Grpc] [Get("one")]
                public Task<Outcome<int>> One() => OperationScript.Current.Answer(1);
            }

            [ApiController("skipping", SkipResourceGates = true)]
            public sealed class SkippingController
            {
                [Grpc] [Authorize] [Get("one")]
                public Task<Outcome<int>> One() => OperationScript.Current.Answer(1);
            }
        }
        """;

    private const string MaskSource = """
        #nullable enable
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Tests;

        namespace Shop
        {
            public sealed record Order(int Number);

            public static class OrderView
            {
                public static string Render(Order order) => order.Number.ToString();
            }

            [McpToolHost]
            public partial class ShopMcp : McpHost;

            [ApiController("masked")]
            public sealed class MaskedController
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("m.plain", Description = "plain", Mask = "No such order", View = typeof(OrderView))]
                [Grpc] [Get("plain")]
                public Task<Outcome<Order>> Plain() => OperationScript.Current.Answer(new Order(1));

                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("m.both", Description = "both", Mask = "No \"such\" \\ order\n€",
                    EntryMask = "  Spaced entry  ",
                    PublishedRefusals = new[] { "Closed \"q\" \\ b\n€😀", " padded " }, View = typeof(OrderView))]
                [Grpc] [Get("both")]
                public Task<Outcome<Order>> Both() => OperationScript.Current.Answer(new Order(1));

                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("m.owned", Description = "owned", Mask = "Hidden", View = typeof(OrderView))]
                [Grpc] [Authorize] [Get("owned")]
                public Task<Outcome<Order>> Owned() => OperationScript.Current.Answer(new Order(1));
            }
        }
        """;

    private const string Catch = "catch (global::Neemle.ApiLite.Tests.OperationUniqueViolation)";

    private const string Enter = "global::Neemle.ApiLite.Tests.OperationScript.Enter";

    private static readonly Lazy<Assembly> Both = new(() => Load(Source, Properties(Enter, Catch)));

    private static readonly Lazy<Assembly> ActorOnly = new(() => Load(Source, Properties(Enter, "none")));

    private static readonly Lazy<Assembly> CatchOnly = new(() => Load(Source, Properties("none", Catch)));

    private static readonly Lazy<Assembly> Empty = new(() => Load(Source, Properties("", "")));

    private static readonly Lazy<Assembly> Masked = new(() => Load(MaskSource, Properties(Enter, Catch)));

    [Theory(DisplayName = "[QA237] bytes of a wide set of result types equal REST's")]
    [InlineData("WideController_GetRich", "rich")]
    [InlineData("WideController_Listed", "list")]
    [InlineData("WideController_Mapped", "map")]
    [InlineData("WideController_Paged", "page")]
    [InlineData("WideController_Maybe", "maybe")]
    [InlineData("WideController_Words", "text")]
    [InlineData("WideController_Enumerated", "color")]
    [InlineData("WideController_Nothing", "empty")]
    public async Task Bytes(string action, string route)
    {
        var rest = await Rest(Both.Value, "/api/v1/wide/" + route, Context(new OperationScript(), User));
        var result = await Call(Both.Value, action, Context(new OperationScript(), User));

        output.WriteLine(route + " REST " + rest.StatusCode + " " + rest.Text);
        Assert.Equal(200, rest.StatusCode);
        Assert.Equal(CallStatus.Ok, result.Status);
        Assert.Equal(rest.Text, Encoding.UTF8.GetString(result.Value!));
        Assert.Equal(rest.Body, result.Value);
    }

    [Fact(DisplayName = "[QA237] a unique violation thrown while the value is written answers as REST does")]
    public async Task Violation_while_writing()
    {
        var rest = await Rest(Both.Value, "/api/v1/wide/boom", Context(new OperationScript(), User));
        var result = await Call(Both.Value, "WideController_Boom", Context(new OperationScript(), User));

        Assert.Equal(409, rest.StatusCode);
        Assert.Equal(CallStatus.Conflict, result.Status);
        Assert.Null(result.Value);
    }

    [Fact(DisplayName = "[QA237] actor without catch, and catch without actor, are independent")]
    public async Task Switches_are_independent()
    {
        var actor = new OperationScript { Thrown = new OperationUniqueViolation() };
        await Assert.ThrowsAsync<OperationUniqueViolation>(
            () => Call(ActorOnly.Value, "FaultyController_One", Context(actor, User)));
        Assert.Equal(["enter " + User, "controller", "action", "exit"], actor.Log);

        var caught = new OperationScript { Thrown = new OperationUniqueViolation() };
        var result = await Call(CatchOnly.Value, "FaultyController_One", Context(caught, "not-a-guid"));
        Assert.Equal(CallStatus.Conflict, result.Status);
        Assert.Equal(["controller", "action"], caught.Log);

        var empty = new OperationScript();
        var ok = await Call(Empty.Value, "FaultyController_One", Context(empty, "not-a-guid"));
        Assert.Equal(CallStatus.Ok, ok.Status);
        Assert.Equal(["controller", "action"], empty.Log);
    }

    [Fact(DisplayName = "[QA237] a controller that throws leaves the actor scope, and is outside the catch as on REST")]
    public async Task Constructor_throws()
    {
        OperationScript Failing() => new()
        {
            Thrown = new OperationUniqueViolation(), Error = OutcomeError.Conflict("ctor too"),
        };
        var rest = Failing();
        await Assert.ThrowsAsync<OperationUniqueViolation>(
            () => Rest(Both.Value, "/api/v1/faulty/one", Context(rest, User)));
        var call = Failing();
        await Assert.ThrowsAsync<OperationUniqueViolation>(
            () => Call(Both.Value, "FaultyController_One", Context(call, User)));

        Assert.Equal(["enter " + User, "controller", "exit"], rest.Log);
        Assert.Equal(rest.Log, call.Log);
    }

    [Fact(DisplayName = "[QA237] under the real CallToken the action sees the deadline and the caller leaving")]
    public async Task Call_token_lifecycle()
    {
        var script = new OperationScript();
        var context = Context(script, User);
        using var aborted = new CancellationTokenSource();
        context.RequestAborted = aborted.Token;
        using (var token = new CallToken(context, TimeSpan.FromMilliseconds(200), TimeProvider.System))
        {
            var result = await ProtocolFault.GuardAsync(
                context, () => Call(Both.Value, "SlowController_Wait", context, token.Token));

            Assert.Equal(CallStatus.Internal, result.Status);
            Assert.True(token.DeadlinePassed);
            Assert.False(aborted.IsCancellationRequested);
            Assert.True(script.Token.IsCancellationRequested);
            Assert.Equal(token.Token, script.Token);
            Assert.NotEqual(aborted.Token, script.Token);
        }

        var left = new OperationScript();
        var second = Context(left, User);
        using var caller = new CancellationTokenSource();
        second.RequestAborted = caller.Token;
        using var live = new CallToken(second, null, TimeProvider.System);
        await Call(Both.Value, "SlowController_Hold", second, live.Token);
        Assert.False(left.Token.IsCancellationRequested);
        await caller.CancelAsync();
        Assert.True(left.Token.IsCancellationRequested);
        Assert.NotEqual(caller.Token, left.Token);
    }

    [Fact(DisplayName = "[QA237] which of the edge actions get a call")]
    public void Edge_actions()
    {
        Assert.Null(Find(Both.Value, "ManyController_SecondVerbHooked"));
        Assert.Null(Find(Both.Value, "ManyController_FirstVerbHooked"));
        Assert.NotNull(Find(Both.Value, "ClassController_One"));
        Assert.NotNull(Find(Both.Value, "SkippingController_One"));
    }

    [Theory(DisplayName = "[QA237] class-level [Authorize] and a skipping controller authenticate and enter the actor")]
    [InlineData("ClassController_One")]
    [InlineData("SkippingController_One")]
    public async Task Class_authorize(string action)
    {
        var nobody = new OperationScript();
        var refused = await Call(Both.Value, action, Context(nobody, null));
        Assert.Equal(CallStatus.Unauthenticated, refused.Status);
        Assert.Empty(nobody.Log);

        var somebody = new OperationScript();
        var ok = await Call(Both.Value, action, Context(somebody, User));
        Assert.Equal(CallStatus.Ok, ok.Status);
        Assert.Equal(["enter " + User, "action", "exit"], somebody.Log);
    }

    private static readonly string[] Messages =
    [
        "", " ", "No such order", "No \"such\" \\ order\n€", "Spaced entry", "  Spaced entry  ", "spaced entry",
        "Closed \"q\" \\ b\n€😀", "closed \"q\" \\ b\n€😀", " padded ", "padded", "{id}", "Order 7 is secret",
    ];

    [Theory(DisplayName = "[QA237] NotFound and Forbidden are one answer on a masked action, equal to the tool's")]
    [InlineData("Plain", "m.plain")]
    [InlineData("Both", "m.both")]
    [InlineData("Owned", "m.owned")]
    public async Task Masked_matrix(string action, string tool)
    {
        var published = action == "Both" ? new[] { "Closed \"q\" \\ b\n€😀", " padded " } : [];
        var wrong = new List<string>();
        foreach (var message in Messages)
        {
            var missing = await Answered(action, OutcomeError.NotFound(message));
            var denied = await Answered(action, OutcomeError.Forbidden(message));
            var asTool = Tool(tool, OutcomeError.Forbidden(message));
            var asToolMissing = Tool(tool, OutcomeError.NotFound(message));
            var line = $"[{message}] nf={missing.Status}:{missing.Text} f={denied.Status}:{denied.Text} "
                + $"tool={asTool.Text}|{asTool.Kind}";
            output.WriteLine(line);
            var passed = published.Contains(message);
            if (denied.Text != asTool.Text || missing.Text != asToolMissing.Text) wrong.Add("tool " + line);
            if (!passed && (missing.Status != CallStatus.NotFound || denied.Status != CallStatus.NotFound
                || missing.Text != denied.Text)) wrong.Add("mask " + line);
            if (passed && (missing.Status != CallStatus.NotFound || denied.Status != CallStatus.Forbidden
                || missing.Text != message || denied.Text != message)) wrong.Add("published " + line);
            Assert.Null(missing.Value);
            Assert.Null(denied.Value);
            Assert.Empty(denied.Errors);
            Assert.False(denied.Truncated);
        }

        Assert.Empty(wrong);
    }

    private static Task<CallResult> Answered(string action, OutcomeError error) =>
        Call(Masked.Value, "MaskedController_" + action, Context(new OperationScript { Error = error }, User));

    private static McpSecurityHarness.Answer Tool(string tool, OutcomeError error)
    {
        OperationScript.Current = new OperationScript { Error = error };
        var assembly = Masked.Value;
        var host = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);
        var built = new McpSecurityHarness.Built(assembly, host, "", "", []);
        return McpSecurityHarness.CallOn(
            built, tool, "{}", User, new McpSecurityHarness.Setup(Instance: new OpenAdmissionStage()));
    }
}
