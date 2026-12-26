using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.PollRig;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PollAccessTests
{
    private const string RegionA = "{\"region\":\"a\"}";
    private const string RegionB = "{\"region\":\"b\"}";

    private static readonly string Forbidden = Failure(-32024, "Forbidden");

    private static string With(string arguments) => Params(more: "\"arguments\":" + arguments);

    private static McpEventBatch One(McpEventRead read) => new(
        [new McpEventOccurrence("evt_1", read.Name, DateTimeOffset.UnixEpoch, EventSourceRig.Json("{}"), "c")],
        "c", false, false);

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC5] a poll for arguments A never answers an occurrence published "
                        + "for arguments B")]
    public async Task Arguments_isolate()
    {
        using var rig = new PollRig();
        var from = await rig.From(RegionA);
        await rig.Publish("evt_a", arguments: RegionA);
        await rig.Publish("evt_b", arguments: RegionB);
        await rig.Publish("evt_none");

        var a = await rig.PollAsync(Params(from, "\"arguments\":" + RegionA));
        var b = await rig.PollAsync(Params(from, "\"arguments\":" + RegionB));
        var none = await rig.PollAsync(Params(from));

        Assert.Equal(["evt_a"], Ids(a.Body));
        Assert.Equal(["evt_b"], Ids(b.Body));
        Assert.Equal(["evt_none"], Ids(none.Body));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC5] the type's Gate receives the request's arguments on every poll, "
                        + "{} when absent, and refusing arguments B serves no occurrence while A is served")]
    public async Task The_gate_sees_the_arguments()
    {
        var seen = new List<string>();
        var source = new PollSource(One);
        using var rig = new PollRig(
            services: services => services.AddSingleton<IMcpEventSource>(source),
            security: new McpToolSecurity(McpToolAccess.Public, call =>
            {
                seen.Add(call.Arguments.GetRawText());
                return Task.FromResult(seen[^1] != RegionB);
            }));

        var a = await rig.PollAsync(With(RegionA));
        var b = await rig.PollAsync(With(RegionB));
        var absent = await rig.PollAsync(Params());

        Assert.Equal(["evt_1"], Ids(a.Body));
        GoldenJson.AssertByteExact(Forbidden, b.Body);
        Assert.Equal(["evt_1"], Ids(absent.Body));
        Assert.Equal([RegionA, RegionB, "{}"], seen);
        Assert.Equal(2, source.Reads.Count);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC7] each of the application's checks is asked on every poll: once "
                          + "it denies, the next poll answers -32024 and the source is not called")]
    [InlineData("permission")]
    [InlineData("gate")]
    [InlineData("stage")]
    public async Task Nothing_is_cached(string check)
    {
        var checks = new Checks();
        var source = new PollSource(One);
        using var rig = Checked(checks, source, McpToolAccess.Permission("events.read"));

        var admitted = await rig.PollAsync(Params());
        checks.Denying = check;
        var denied = await rig.PollAsync(Params());

        Assert.Equal(["evt_1"], Ids(admitted.Body));
        GoldenJson.AssertByteExact(Forbidden, denied.Body);
        Assert.Single(source.Reads);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC7] a check that throws denies")]
    [InlineData("permission")]
    [InlineData("gate")]
    [InlineData("stage")]
    public async Task A_throwing_check_denies(string check)
    {
        var checks = new Checks { Throwing = check };
        var source = new PollSource(One);
        using var rig = Checked(checks, source, McpToolAccess.Permission("events.read"));

        var reply = await rig.PollAsync(Params());

        GoldenJson.AssertByteExact(Forbidden, reply.Body);
        Assert.Empty(source.Reads);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC7] the checks are asked in the order of tools/call: gate, admission "
                        + "stage, access")]
    public async Task The_order_of_the_checks()
    {
        var checks = new Checks();
        using var rig = Checked(checks, new PollSource(One), McpToolAccess.Permission("events.read"));

        await rig.PollAsync(Params());

        Assert.Equal(["gate", "stage", "permission"], checks.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC7] an admission stage that answered the response itself keeps its "
                        + "answer and the source is not called")]
    public async Task A_stage_that_answered()
    {
        var checks = new Checks { Denying = "stage", Answering = true };
        var source = new PollSource(One);
        using var rig = Checked(checks, source, McpToolAccess.Public);

        var reply = await rig.PollAsync(Params());

        Assert.Equal((429, "slow down"), reply);
        Assert.Empty(source.Reads);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-111 AC7] the type's declared access is applied to the caller")]
    [InlineData(McpAccessKind.Authenticated, null, false)]
    [InlineData(McpAccessKind.Authenticated, PollRig.User, true)]
    [InlineData(McpAccessKind.Permission, null, false)]
    [InlineData(McpAccessKind.Permission, PollRig.User, false)]
    public async Task The_declared_access(McpAccessKind kind, string? user, bool served)
    {
        var access = kind == McpAccessKind.Authenticated
            ? McpToolAccess.Authenticated
            : McpToolAccess.Permission("events.read");
        using var rig = new PollRig(security: new McpToolSecurity(access));

        var reply = await rig.PollAsync(Params(), user);

        Assert.Equal(!served, reply.Body == Forbidden);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-111 AC14] a type with a Gate and a Permission access is listed to any "
                        + "signed-in caller, and that caller lacking the permission is refused by events/poll")]
    public async Task Listed_but_refused()
    {
        var security = new McpToolSecurity(McpToolAccess.Permission("events.read"), _ => Task.FromResult(true));
        using var rig = new PollRig(
            services: services => services.AddSingleton<IAuthorizer>(new EndpointRuntimeHarness.StubAuthorizer(false)),
            security: security);

        var signedIn = await rig.ListAsync(PollRig.User);
        var anonymous = await rig.ListAsync(null);
        var polled = await rig.PollAsync(Params());

        Assert.Equal(PollRig.Orders, Assert.Single(Events(signedIn.Body)).GetProperty("name").GetString());
        Assert.Empty(Events(anonymous.Body));
        GoldenJson.AssertByteExact(Forbidden, polled.Body);
    }

    private static PollRig Checked(Checks checks, PollSource source, McpToolAccess access) => new(
        services: services => services.AddSingleton<IMcpEventSource>(source)
            .AddSingleton<IAuthorizer>(checks).AddSingleton<IAdmissionStage>(checks),
        security: new McpToolSecurity(access, checks.GateAsync));

    private sealed class Checks : IAuthorizer, IAdmissionStage
    {
        internal List<string> Asked { get; } = [];

        internal string? Denying { get; set; }

        internal string? Throwing { get; init; }

        internal bool Answering { get; init; }

        public Task<bool> HasPermissionAsync(string userId, string permission) =>
            Task.FromResult(Verdict("permission"));

        internal Task<bool> GateAsync(McpToolInvocation call) => Task.FromResult(Verdict("gate"));

        public async ValueTask<bool> AdmitAsync(HttpContext ctx)
        {
            var admitted = Verdict("stage");
            if (admitted || !Answering) return admitted;
            ctx.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            await ctx.Response.Body.WriteAsync("slow down"u8.ToArray());
            return false;
        }

        private bool Verdict(string check)
        {
            Asked.Add(check);
            return Throwing == check ? throw new InvalidOperationException("the check failed") : Denying != check;
        }
    }
}
