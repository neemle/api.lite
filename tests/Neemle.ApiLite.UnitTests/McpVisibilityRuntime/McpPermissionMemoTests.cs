using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpPermissionMemoTests
{
    private const string Read = "items.read";

    private const string Write = "items.write";

    private static VisibilityHost Host() => new(
        Specs("g.one", "g.two", "g.three"),
        Rows(
            ("g.one", new McpGeneratedToolAccess(true, Read, false)),
            ("g.two", new McpGeneratedToolAccess(true, Read, false)),
            ("g.three", new McpGeneratedToolAccess(true, Write, false))));

    private static void AddEntries(IMcpToolRegistry registry)
    {
        registry.Add(RuntimeEntries.With("r.one", McpToolAccess.Permission(Write)));
        registry.Add(RuntimeEntries.With("r.two", McpToolAccess.Permission(Read)));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC6] a list over 5 tools (3 generated, 2 registry) that share 2 "
                        + "permissions asks the authorizer exactly 2 questions, one per distinct permission")]
    public async Task One_question_per_permission()
    {
        var authorizer = new StubAuthorizer((_, _) => Task.FromResult(true));
        await using var world = new RuntimeWorld(authorizer);
        AddEntries(world.Registry);

        var names = await world.NamesAsync(Host(), Granted);

        Assert.Equal(5, names.Length);
        Assert.Equal([Read, Write], authorizer.Asked.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC6] the answers are kept for the request only: a second request asks "
                        + "again, so a permission that changed between two requests is seen on the next list")]
    public async Task The_memo_does_not_outlive_the_request()
    {
        var revoked = false;
        var authorizer = new StubAuthorizer((_, permission) => Task.FromResult(!(revoked && permission == Write)));
        await using var world = new RuntimeWorld(authorizer);
        AddEntries(world.Registry);

        var before = await world.NamesAsync(Host(), Granted);
        revoked = true;
        var after = await world.NamesAsync(Host(), Granted);

        Assert.Equal(4, authorizer.Asked.Length);
        Assert.Equal(5, before.Length);
        Assert.Equal(["g.one", "g.two", "r.two"], after.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC6] the memo is per caller: two callers of one provider are asked "
                        + "separately and never share an answer")]
    public async Task The_memo_is_not_shared_between_callers()
    {
        var authorizer = new StubAuthorizer((user, _) => Task.FromResult(user == Granted));
        await using var world = new RuntimeWorld(authorizer);
        AddEntries(world.Registry);

        var granted = await world.NamesAsync(Host(), Granted);
        var plain = await world.NamesAsync(Host(), Plain);

        Assert.Equal((5, 0), (granted.Length, plain.Length));
        Assert.Equal(4, authorizer.Asked.Length);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC6] an authorizer that throws any exception type is asked once per "
                          + "permission too, and every tool that shares the permission is omitted without the text "
                          + "on the wire")]
    [MemberData(nameof(Types))]
    public async Task A_throwing_authorizer_is_asked_once_per_permission(string type)
    {
        var authorizer = StubAuthorizer.Throwing(Failures.Of(type));
        await using var world = new RuntimeWorld(authorizer);
        AddEntries(world.Registry);

        var wire = await world.ListAsync(Host(), Granted);

        Assert.Empty(VisibilityCallers.NamesOf(wire));
        Assert.Equal(2, authorizer.Asked.Length);
        Assert.DoesNotContain(Failures.Secret, wire, StringComparison.Ordinal);
    }

    public static TheoryData<string> Types => Failures.Types;

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC6] over HTTP each tools/list request asks one question per "
                        + "permission and the next request asks again")]
    public async Task One_question_per_permission_over_http()
    {
        var authorizer = new StubAuthorizer((_, _) => Task.FromResult(true));
        await using var rig = await RuntimeRig.StartAsync(
            Registration(Specs("g.one", "g.two", "g.three"), Rows(
                ("g.one", new McpGeneratedToolAccess(true, Read, false)),
                ("g.two", new McpGeneratedToolAccess(true, Read, false)),
                ("g.three", new McpGeneratedToolAccess(true, Write, false)))),
            services => services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>()
                .AddSingleton<IAuthorizer>(authorizer));
        AddEntries(rig.Registry);

        var first = await rig.ListAsync(modern: true, Granted);
        var asked = authorizer.Asked.Length;
        await rig.ListAsync(modern: false, Granted);

        Assert.Equal(5, first.Names().Length);
        Assert.Equal((2, 4), (asked, authorizer.Asked.Length));
    }
}
