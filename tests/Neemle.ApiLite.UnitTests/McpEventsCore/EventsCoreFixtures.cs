using Xunit;

namespace Neemle.ApiLite.Tests;

internal static class EventsCoreFixtures
{
    internal const string InputObject = """{"type":"object"}""";

    internal const string PayloadObject = """{"type":"object","properties":{"id":{"type":"string"}}}""";

    internal const string User = "11111111-1111-1111-1111-111111111111";

    internal const string Other = "22222222-2222-2222-2222-222222222222";

    internal static McpToolSecurity Public => new(McpToolAccess.Public);

    internal static McpEventType Type(
        string name, McpToolSecurity? security = null, McpEventDelivery delivery = McpEventDelivery.Poll,
        string description = "an event") =>
        new(name, description, delivery, InputObject, PayloadObject) { Security = security ?? Public };

    internal static McpEventType WithoutAccess(string name) =>
        new(name, "an event", McpEventDelivery.Poll, InputObject, PayloadObject);

    internal static IReadOnlyList<string> Names(McpEventTypeSnapshot snapshot) =>
        [.. snapshot.Ordered().Select(x => x.Name)];

    internal static McpRegistryException Refusal(Action refused) => Assert.Throws<McpRegistryException>(refused);
}
