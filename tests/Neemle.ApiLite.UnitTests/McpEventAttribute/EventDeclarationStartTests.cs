using Microsoft.AspNetCore.Builder;
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.EventDeclarationFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventDeclarationStartTests
{
    private const string Good = "\n[McpEvent(\"good\")] [Authorize] public sealed record Good(string Id);";

    private const string User = EventsCoreFixtures.User;

    private sealed class Declaring(params McpEventType[] types) : McpHost
    {
        protected override IReadOnlyList<McpEventType> EventTypes => types;
    }

    // A host that overrides nothing.
    private sealed class Silent : McpHost;

    private static ApiLiteMcpHostRegistration Hosting(params McpEventType[] types) =>
        new("apil114.declaring", nameof(Declaring), _ => new Declaring(types));

    [Theory(DisplayName = "[SEC][UC-045] [APIL-114 AC6] a declaration the registry refuses stops the start, naming the "
                          + "type, with nothing registered, the valid sibling included")]
    [InlineData("[McpEvent(\"bad\")] public sealed record Bad(string Id);",
        "'bad' refused: declares no access", "APILITE053")]
    [InlineData("[McpEvent(\"good\")] [Authorize] public sealed record Bad(string Id);",
        "its name equals", "APILITE052")]
    [InlineData("[McpEvent(\"GOOD\")] [Authorize] public sealed record Bad(string Id);",
        "its name equals", "APILITE052")]
    [InlineData("[McpEvent(\"\")] [Authorize] public sealed record Bad(string Id);", "has an empty name", "")]
    [InlineData("[McpEvent(null!)] [Authorize] public sealed record Bad(string Id);", "has an empty name", "")]
    [InlineData("[McpEvent(\"{LONG}\")] [Authorize] public sealed record Bad(string Id);",
        "has a name over 128 characters", "")]
    [InlineData("[McpEvent(\"bad\", Description = null!)] [Authorize] public sealed record Bad(string Id);",
        "has no description text", "")]
    [InlineData("[McpEvent(\"bad\")] [Authorize] public sealed record Bad(object Blob);",
        "has no payload schema", "APILITE068")]
    [InlineData("[McpEvent(\"bad\", Arguments = typeof(int[]))] [Authorize] public sealed record Bad(string Id);",
        "has no input schema", "APILITE068")]
    [InlineData("[McpEvent(\"bad\", Arguments = typeof(List<>))] [Authorize] public sealed record Bad(string Id);",
        "has no input schema", "APILITE068")]
    [InlineData("[McpEvent(\"bad\", Delivery = McpEventDelivery.Webhook)] [Authorize] public sealed record Bad(int N);",
        "a delivery mode the host did not enable", "")]
    [InlineData("[McpEvent(\"bad\", Delivery = (McpEventDelivery)8)] [Authorize] public sealed record Bad(int N);",
        "a delivery mode that does not exist", "")]
    public void A_refused_declaration_stops_the_start(string bad, string reason, string reported)
    {
        var host = Load(
            bad.Replace("{LONG}", new string('a', 129), StringComparison.Ordinal) + Good,
            reported.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        using var services = Services();

        var refused = Assert.Throws<McpRegistryException>(() => Seed(services, host));

        Assert.Contains(reason, refused.Message, StringComparison.Ordinal);
        Assert.Empty(Registered(services).Types);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-114 AC6] a permission type starts only where an authorizer can be "
                          + "asked, and a permission with no name never")]
    [InlineData("\"events.read\"", false, "no IAuthorizer is registered")]
    [InlineData("null!", true, "has an empty permission name")]
    public void A_permission_that_cannot_be_asked(string permission, bool authorizer, string reason)
    {
        var host = Load(
            "[McpEvent(\"bad\")] [RequirePermission(" + permission + ")] public sealed record Bad(string Id);" + Good);
        using var services = Services(authorizer: authorizer ? new Holds(User, "events.read") : null);

        var refused = Assert.Throws<McpRegistryException>(() => Seed(services, host));

        Assert.Contains(reason, refused.Message, StringComparison.Ordinal);
        Assert.Empty(Registered(services).Types);
    }

    private static readonly GeneratorCompileHarness.Uncompilable NotAClass = new(
        "the rows put [McpEvent] where only a class may carry it",
        "CS0592 Attribute 'McpEvent' is not valid on this declaration type");

    [Theory(DisplayName = "[UC-045] [APIL-114 AC6] a method, a struct or an interface takes no [McpEvent]")]
    [InlineData("public class C { [McpEvent(\"a\")] public void M() { } }")]
    [InlineData("[McpEvent(\"a\")] public record struct S(int N);")]
    [InlineData("[McpEvent(\"a\")] public interface I { }")]
    public void Only_a_class_declares_an_event_type(string declarations) =>
        Assert.Contains(Run(declarations, NotAClass).Output.GetDiagnostics(), d => d.Id == "CS0592");

    [Fact(DisplayName = "[UC-045] [APIL-114 AC1] an omitted delivery is the host's set and a stated one is kept")]
    public void The_delivery()
    {
        using var services = Services();

        Seed(services, Hosting(
            new McpEventType("omitted", "", 0, EventsCoreFixtures.InputObject, EventsCoreFixtures.PayloadObject,
                EventsCoreFixtures.Public),
            EventsCoreFixtures.Type("stated", delivery: McpEventDelivery.Push)));

        var types = Registered(services).Types;
        Assert.Equal(McpEventDelivery.Poll | McpEventDelivery.Push, types["omitted"].Delivery);
        Assert.Equal(McpEventDelivery.Push, types["stated"].Delivery);
    }

    [Fact(DisplayName = "[UC-045] [APIL-114 AC6] with Events off nothing is registered and nothing is refused")]
    public void Events_off()
    {
        using var services = Services(events: false);

        Seed(services, Hosting(EventsCoreFixtures.WithoutAccess("bad")));

        Assert.Equal(0, services.GetRequiredService<IMcpEventTypeRegistry>().Version);
    }

    [Fact(DisplayName = "[UC-045] [APIL-114 AC8] a host that declares no type changes nothing in the registry")]
    public void No_declared_type()
    {
        using var services = Services();

        Seed(services, new("apil114.silent", nameof(Silent), _ => new Silent()));

        Assert.Equal(0, services.GetRequiredService<IMcpEventTypeRegistry>().Version);
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-114 AC5] declared and run-time names are one namespace: a later Add of "
                        + "'Orders' beside 'orders' is refused, and an earlier one stops the start")]
    public void One_namespace()
    {
        var host = Hosting(EventsCoreFixtures.Type("orders"));
        using var after = Services();
        using var before = Services();
        Seed(after, host);
        before.GetRequiredService<IMcpEventTypeRegistry>().Add(EventsCoreFixtures.Type("Orders"));

        Assert.Throws<McpRegistryException>(
            () => after.GetRequiredService<IMcpEventTypeRegistry>().Add(EventsCoreFixtures.Type("Orders")));
        Assert.Throws<McpRegistryException>(() => Seed(before, host));
        Assert.Equal(["Orders"], EventsCoreFixtures.Names(Registered(before)));
    }

    [Fact(DisplayName = "[SEC][UC-045] [APIL-114 AC6] mapping the MCP path is what stops the start")]
    public async Task Mapping_refuses()
    {
        var host = Hosting(EventsCoreFixtures.WithoutAccess("bad"));

        await Assert.ThrowsAsync<McpRegistryException>(() => VisibilityRig.StartAsync(
            host, options => options.Mcp.Events = true));
    }

    [Fact(DisplayName = "[UC-045] [APIL-114 AC7] a host with no tool and one event type is registered, its MCP path is "
                        + "mapped and events/list lists the type")]
    public async Task An_events_only_host()
    {
        var host = Load(Good);

        await using var rig = await VisibilityRig.StartAsync(
            host,
            options => options.Mcp.Events = true,
            services => services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>());
        var listed = await rig.ModernAsync("events/list", User);
        var tools = await rig.LegacyAsync("tools/list", User);

        Assert.Equal(200, listed.Status);
        Assert.Contains("\"name\":\"good\"", listed.Body, StringComparison.Ordinal);
        Assert.Contains("\"tools\":[]", tools.Body, StringComparison.Ordinal);
    }
}
