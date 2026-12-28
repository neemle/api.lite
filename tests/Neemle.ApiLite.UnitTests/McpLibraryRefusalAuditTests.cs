using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;
using static Neemle.ApiLite.Tests.PollWire;

namespace Neemle.ApiLite.Tests;

// APIL-137: refusals the library decides outside McpHost's own checks, each handed to the
// [assembly: ApiLiteDenialAudit] method.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpLibraryRefusalAuditTests
{
    private const string Guarded = "items.write";

    private const string Recording = """
        [assembly: ApiLiteWriteAudit(typeof(Sec.WriteLog), nameof(Sec.WriteLog.Record))]
        [assembly: ApiLiteDenialAudit(typeof(Neemle.ApiLite.Tests.McpLibraryRefusalAuditTests.Log),
            nameof(Neemle.ApiLite.Tests.McpLibraryRefusalAuditTests.Log.Record))]

        namespace Sec
        {
            public sealed record Written(Guid Id);

            public static class WrittenView
            {
                public static string Render(Written written) => "written";
            }

            public sealed class WriteLog
            {
                public Task Record(Guid actor, string entityType, Guid entityId, string action) => Task.CompletedTask;
            }

            public sealed class OpenController
            {
                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("open.write", Description = "write", Mask = "Unavailable", View = typeof(WrittenView),
                    StampFrom = ".", Audit = "note written")]
                public Task<Outcome<Written>> Write() =>
                    Task.FromResult(Outcome<Written>.Ok(new Written(Guid.Empty)));
            }

            [McpToolHost]
            public partial class OpenMcp : McpHost;
        }
        """;

    public sealed class Log
    {
        public Task Record(Guid actor, string entityType, Guid entityId, string attempted)
        {
            McpSecurityFixtures.Denials.Add(
                new PermissionDenialAudit(actor, Guid.Empty, null, entityType, entityId, attempted));
            return Task.CompletedTask;
        }
    }

    private static readonly Lazy<Built> Actor = new(() => Compile(ModelRestHosts.Usings + Recording, loaded: true));

    private const string PrivateEvent =
        "[McpEvent(\"private\")] [Authorize] public sealed record PrivateEvent(string Id);";

    private static readonly Lazy<Built> Events =
        new(() => Compile(DeclaredVariant(PrivateEvent), loaded: true));

    private static PermissionDenialAudit Row(Guid actor, string kind, string name) =>
        new(actor, Guid.Empty, null, kind, Guid.Empty, name);

    [Theory(DisplayName = "[SEC][UC-041] [APIL-137] a generated tool that a host calls itself, past McpHost, hands the "
                          + "wrapper's refusal of a caller with no user id to the declared denial audit")]
    [InlineData(null, "Unauthorized")]
    [InlineData("service-account", CurrentUserRefusal.Text)]
    public async Task The_wrappers_own_refusal_is_handed_over(string? subject, string text)
    {
        McpSecurityFixtures.Reset();
        using var provider = new ServiceCollection()
            .AddSingleton<McpSecurityFixtures.DeclaredAudit>()
            .BuildServiceProvider();
        var host = DeclaredFixture.Registration.Create(provider);
        var dispatch = typeof(McpHost).GetMethod(
            "Dispatch", BindingFlags.Instance | BindingFlags.NonPublic, null,
            [typeof(string), typeof(IServiceProvider), typeof(McpCaller), typeof(string), typeof(Guid),
                typeof(JsonElement), typeof(CancellationToken)],
            null)!;
        using var arguments = JsonDocument.Parse("{}");

        var answer = Read(await (Task<string>)dispatch.Invoke(host,
        [
            "mixed.auth", provider, new McpCaller(subject), "2", Guid.Empty, arguments.RootElement.Clone(),
            CancellationToken.None,
        ])!);

        Assert.Equal((true, text), (answer.IsError, answer.Text));
        Assert.Equal(Row(Guid.Empty, "mcp.tool", "mixed.auth"), Assert.Single(McpSecurityFixtures.Denials));
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-010] [APIL-137] a public tool that records its actor hands over its refusal of a "
                          + "subject that is not a GUID, and nothing for an anonymous call")]
    [InlineData("service-account", true)]
    [InlineData(null, false)]
    public async Task A_public_tools_subject_refusal_is_handed_over(string? subject, bool refused)
    {
        McpSecurityFixtures.Reset();
        using var provider = new ServiceCollection()
            .AddSingleton<Log>()
            .AddSingleton(Actor.Value.Assembly.GetType("Sec.WriteLog", throwOnError: true)!)
            .BuildServiceProvider();
        using var request = JsonDocument.Parse(McpCallBody.Of("open.write"));

        var answer = Read(await Actor.Value.Registration.Create(provider).AnswerAsync(
            "tools/call", request.RootElement, "2", new McpCaller(subject), provider, new ApiLiteOptions()));

        Assert.Equal(refused, answer.IsError);
        PermissionDenialAudit[] expected = refused ? [Row(Guid.Empty, "mcp.tool", "open.write")] : [];
        Assert.Equal(expected, McpSecurityFixtures.Denials);
    }

    [Fact(DisplayName = "[SEC][UC-047] [APIL-137] a permission of a tool added at run time, in a host with no "
                        + "IAuthorizer to ask, is handed over: the user, the tool's name")]
    public void A_runtime_tool_nobody_can_be_asked_about_is_handed_over()
    {
        var rig = new McpGateRig(authorizer: false);
        rig.Registry.Add(McpGateRig.Entry("rt.perm", McpToolAccess.Permission(Guarded)));

        var answer = rig.Call("rt.perm", McpGateRig.User);

        Assert.Equal(ApiHelpers.ForbiddenText, answer.Text);
        Assert.Equal(
            Row(Guid.Parse(McpGateRig.User), "mcp.tool", "rt.perm"), Assert.Single(McpSecurityFixtures.Denials));
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-137] a permission of an event type added at run time is handed over "
                          + "where there is no IAuthorizer to ask, and is the application's where one refused")]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task An_event_permission_nobody_can_be_asked_about_is_handed_over(bool authorizer, int rows)
    {
        McpSecurityFixtures.Reset();
        McpSecurityFixtures.Decide = (_, _, _) => false;
        using var rig = new PollRig(
            services: services =>
            {
                services.AddSingleton<McpSecurityFixtures.DeclaredAudit>();
                if (authorizer) services.AddSingleton<IAuthorizer, McpSecurityFixtures.Authorizer>();
            },
            security: new McpToolSecurity(McpToolAccess.Permission(Guarded)));
        rig.Services.GetRequiredService<McpBaseCatalogue>().Bind(Events.Value.Registration);

        var answer = await rig.PollAsync(Params(), PollRig.User);

        Assert.Equal(Failure(-32024, "Forbidden"), answer.Body);
        Assert.Equal(rows, McpSecurityFixtures.Denials.Count);
        Assert.All(
            McpSecurityFixtures.Denials,
            row => Assert.Equal(Row(Guid.Parse(PollRig.User), "mcp.event", PollRig.Orders), row));
    }

    [Theory(DisplayName = "[SEC][UC-042] [APIL-137] the refusal answered for invalid arguments of an unlisted tool is "
                          + "handed over; one the admission stage answered is the application's")]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void The_refusal_of_an_unlisted_tool_is_handed_over(bool admitted, int rows)
    {
        var rig = new McpGateRig();
        McpSecurityFixtures.Decide = (_, _, _) => false;
        McpSecurityFixtures.StageAnswer = _ => admitted;
        rig.Registry.Add(McpGateRig.Entry("rt.perm", McpToolAccess.Permission(Guarded)));

        var answer = rig.Call("rt.perm", McpGateRig.User, """{"unknown":1}""");

        Assert.Equal(ApiHelpers.ForbiddenText, answer.Text);
        Assert.Equal(rows, McpSecurityFixtures.Denials.Count);
        Assert.All(
            McpSecurityFixtures.Denials,
            row => Assert.Equal(Row(Guid.Parse(McpGateRig.User), "mcp.tool", "rt.perm"), row));
    }

    [Fact(DisplayName = "[SEC][UC-042] [APIL-137] a refusal a visibility hook decided for a call with invalid "
                        + "arguments is the application's: nothing is handed to the denial audit")]
    public async Task A_hooks_refusal_of_invalid_arguments_is_not_handed_over()
    {
        McpSecurityFixtures.Reset();
        var hook = StubHook.Removing("mixed.public");
        using var provider = new ServiceCollection()
            .AddSingleton<McpSecurityFixtures.DeclaredAudit>()
            .AddSingleton<IMcpVisibilityHook>(hook)
            .BuildServiceProvider();
        using var request = JsonDocument.Parse(McpCallBody.Of("mixed.public", """{"unknown":1}"""));

        var answer = Read(await DeclaredFixture.Registration.Create(provider).AnswerAsync(
            "tools/call", request.RootElement, "2", new McpCaller(McpGateRig.User), provider, new ApiLiteOptions()));

        Assert.Equal((true, ApiHelpers.ForbiddenText), (answer.IsError, answer.Text));
        Assert.Equal("mixed.public", Assert.Single(Assert.Single(hook.Shown)));
        Assert.Empty(McpSecurityFixtures.Denials);
    }
}
