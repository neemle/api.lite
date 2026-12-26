using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EventDeclarationFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventDeclarationSchemaTests
{
    private const string Two = """
        public sealed record Filter(string Region);

        [McpEvent("orders.created", Description = "An order was created", Delivery = McpEventDelivery.Poll,
            Arguments = typeof(Filter))]
        [Authorize]
        public sealed record OrderCreated(string OrderId, int Quantity, string? Note);

        [McpEvent("alert.raised")]
        [RequirePermission("alerts.read")]
        public sealed record AlertRaised(string Text);
        """;

    // Written from the schema rules: every member required in declaration order, a nullable one with a null type.
    private const string AlertListed =
        """{"name":"alert.raised","description":"","delivery":["poll","push"]"""
        + ""","inputSchema":{"type":"object","required":[],"properties":{}}"""
        + ""","payloadSchema":{"type":"object","required":["text"],"properties":{"text":{"type":"string"}}}}""";

    private const string OrderListed =
        """{"name":"orders.created","description":"An order was created","delivery":["poll"]"""
        + ""","inputSchema":{"type":"object","required":["region"],"properties":{"region":{"type":"string"}}}"""
        + ""","payloadSchema":{"type":"object","required":["orderId","quantity","note"],"properties":"""
        + """{"orderId":{"type":"string"},"quantity":{"type":"integer"},"note":{"type":["string","null"]}}}}""";

    private const string Head = """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","events":[""";

    private const string User = EventsCoreFixtures.User;

    [Fact(DisplayName = "[SEC][UC-045] [APIL-114 AC1] two declared types are listed with the schemas of their records, "
                        + "the stated delivery or the host's, and no registration line in the fixture")]
    public async Task The_declared_types_are_listed()
    {
        using var services = Services(authorizer: new Holds(User, "alerts.read"));
        Seed(services, Load(Two));

        var reply = await ListAsync(services, User);

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Head + AlertListed + "," + OrderListed + "]}}", reply.Body);
    }

    [Theory(DisplayName = "[SEC][UC-045] [APIL-114 AC3] a permission type is listed to its holder only and a signed-in "
                          + "type to no anonymous caller")]
    [InlineData(User, true, true)]
    [InlineData(EventsCoreFixtures.Other, false, true)]
    [InlineData(null, false, false)]
    public async Task The_declared_access_is_applied(string? user, bool alert, bool order)
    {
        using var services = Services(authorizer: new Holds(User, "alerts.read"));
        Seed(services, Load(Two));

        var reply = await ListAsync(services, user);

        Assert.Equal(alert, reply.Body.Contains("alert.raised", StringComparison.Ordinal));
        Assert.Equal(order, reply.Body.Contains("orders.created", StringComparison.Ordinal));
    }

    private const string Members = """
        (string OrderId, decimal? Total, IReadOnlyList<Line> Lines, Dictionary<string, int> Counts, Line? First)
        """;

    private const string Parity = """
        public sealed record Line(string Sku, int Count);

        [McpEnvelope]
        public sealed record Created
        """ + Members + """
        ;

        [McpEnvelope]
        public sealed record Filter(string Region, Guid? Id);

        public static class View
        {
            public static string Render(Created created) => "";
            public static string Render(Filter filter) => "";
        }

        public class Tools
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("created.get", Description = "d", Mask = "m", View = typeof(View))]
            public Task<Outcome<Created>> Get() => throw new NotImplementedException();

            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("filter.get", Description = "d", Mask = "m", View = typeof(View))]
            public Task<Outcome<Filter>> Filtered() => throw new NotImplementedException();
        }

        [McpEvent("orders.created", Arguments = typeof(Filter))]
        [Authorize]
        public sealed record Occurred
        """ + Members + ";";

    [Fact(DisplayName = "[UC-045] [APIL-114 AC2] the payload and arguments schemas are byte for byte the outputSchema "
                        + "the tool path publishes for an envelope with the same members")]
    public void One_walk_writes_both()
    {
        var run = Run(Parity, new McpToolGenerator(), new RegistrationGenerator());

        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var published = CSharpSyntaxTree.ParseText(run.Text("ApiLite.McpTools.g.cs")).GetRoot()
            .DescendantTokens().Select(t => t.Value as string)
            .Where(t => t is not null && t.StartsWith("{\"type\":\"object\"", StringComparison.Ordinal)).ToList();
        var declared = Assert.Single(Declared(run));
        Assert.Equal(2, published.Count);
        // Each with its own envelope: the input with Filter's, the payload with Created's.
        Assert.Equal(
            Assert.Single(published, text => text!.Contains("\"region\"", StringComparison.Ordinal)), declared[3]);
        Assert.Equal(
            Assert.Single(published, text => text!.Contains("\"orderId\"", StringComparison.Ordinal)), declared[4]);
        Assert.NotEqual(declared[3], declared[4]);
    }
}
