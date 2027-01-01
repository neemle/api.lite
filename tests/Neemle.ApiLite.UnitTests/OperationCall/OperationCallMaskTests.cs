using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.OperationCallFixture;

namespace Neemle.ApiLite.Tests;

// APIL-237 AC5 (UC-058 S8): on a masked action the operation call answers what the action's MCP tool answers. Each row
// is asked of both.
[Trait("Layer", "Unit")]
public sealed class OperationCallMaskTests
{
    private const string User = "11111111-1111-1111-1111-111111111111";

    private const string Source = """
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
                [Grpc] [Soap] [Get("plain")]
                public Task<Outcome<Order>> Plain() => OperationScript.Current.Answer(new Order(1));

                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("m.entry", Description = "entry", Mask = "No such order", EntryMask = "No such entry",
                    View = typeof(OrderView))]
                [Grpc] [Get("entry")]
                public Task<Outcome<Order>> Entry() => OperationScript.Current.Answer(new Order(1));

                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("m.published", Description = "published", Mask = "No such order",
                    PublishedRefusals = new[] { "Order is closed", "Order is locked" }, View = typeof(OrderView))]
                [Soap] [Get("published")]
                public Task<Outcome<Order>> Published() => OperationScript.Current.Answer(new Order(1));

                [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
                [McpTool("m.both", Description = "both", Mask = "No such order", EntryMask = "No such entry",
                    PublishedRefusals = new[] { "Order is closed" }, View = typeof(OrderView))]
                [Grpc] [Get("both")]
                public Task<Outcome<Order>> Both() => OperationScript.Current.Answer(new Order(1));

                [Grpc] [Get("open")]
                public Task<Outcome<Order>> Open() => OperationScript.Current.Answer(new Order(1));
            }
        }
        """;

    private static readonly Lazy<Assembly> Built = new(() => Load(Source));

    [Theory(DisplayName = "[APIL-237 AC5, AC7] NotFound and Forbidden of a masked action are NotFound with the mask, "
        + "a published refusal passes through, on the call as on MCP")]
    [InlineData("Plain", "m.plain", OutcomeErrorKind.NotFound, "Order 7 is not here",
        CallStatus.NotFound, "No such order", null)]
    [InlineData("Plain", "m.plain", OutcomeErrorKind.Forbidden, "Order 7 is not yours",
        CallStatus.NotFound, "No such order", null)]
    [InlineData("Plain", "m.plain", OutcomeErrorKind.Validation, "Too many", CallStatus.BadRequest, "Too many",
        "validation")]
    [InlineData("Plain", "m.plain", OutcomeErrorKind.Conflict, "Taken", CallStatus.Conflict, "Taken", "conflict")]
    [InlineData("Entry", "m.entry", OutcomeErrorKind.NotFound, "No such entry",
        CallStatus.NotFound, "No such entry", null)]
    [InlineData("Entry", "m.entry", OutcomeErrorKind.Forbidden, "No such entry",
        CallStatus.NotFound, "No such entry", null)]
    [InlineData("Entry", "m.entry", OutcomeErrorKind.Forbidden, "Not yours",
        CallStatus.NotFound, "No such order", null)]
    [InlineData("Published", "m.published", OutcomeErrorKind.Forbidden, "Order is closed",
        CallStatus.Forbidden, "Order is closed", "forbidden")]
    [InlineData("Published", "m.published", OutcomeErrorKind.NotFound, "Order is locked",
        CallStatus.NotFound, "Order is locked", "notFound")]
    [InlineData("Published", "m.published", OutcomeErrorKind.Forbidden, "Order is Closed",
        CallStatus.NotFound, "No such order", null)]
    [InlineData("Both", "m.both", OutcomeErrorKind.Forbidden, "Order is closed",
        CallStatus.Forbidden, "Order is closed", "forbidden")]
    [InlineData("Both", "m.both", OutcomeErrorKind.NotFound, "No such entry",
        CallStatus.NotFound, "No such entry", null)]
    [InlineData("Both", "m.both", OutcomeErrorKind.NotFound, "Gone", CallStatus.NotFound, "No such order", null)]
    public async Task A_masked_action_answers_as_its_tool(
        string action, string tool, OutcomeErrorKind kind, string message, CallStatus status, string text,
        string? toolKind)
    {
        var script = new OperationScript { Error = new OutcomeError(kind, message) };

        var result = await Call(Built.Value, "MaskedController_" + action, Context(script, User));
        var answer = Tool(tool);

        Assert.Equal(status, result.Status);
        Assert.Equal(text, result.Text);
        Assert.Null(result.Value);
        Assert.True(answer.IsError);
        Assert.Equal(text, answer.Text);
        Assert.Equal(toolKind, answer.Kind);
    }

    [Theory(DisplayName = "[APIL-237 AC5] an action with no [McpTool] keeps NotFound and Forbidden apart")]
    [InlineData(OutcomeErrorKind.NotFound, CallStatus.NotFound)]
    [InlineData(OutcomeErrorKind.Forbidden, CallStatus.Forbidden)]
    public async Task An_unmasked_action_keeps_its_kind(OutcomeErrorKind kind, CallStatus status)
    {
        var script = new OperationScript { Error = new OutcomeError(kind, "Order 7 is not here") };

        var result = await Call(Built.Value, "MaskedController_Open", Context(script, User));

        Assert.Equal(status, result.Status);
        Assert.Equal("Order 7 is not here", result.Text);
    }

    [Fact(DisplayName = "[APIL-237 AC5] an [McpTool] that declares no mask wording, which no tool host takes, masks "
        + "nothing")]
    public async Task A_tool_with_no_mask_masks_nothing()
    {
        var source = Source.Replace("[McpToolHost]\n    public partial class ShopMcp : McpHost;", "",
                StringComparison.Ordinal)
            .Replace("Mask = \"No such order\", View", "View", StringComparison.Ordinal);
        Assert.DoesNotContain("ShopMcp", source, StringComparison.Ordinal);
        var run = Generate(source, BuildProperties.None, new ProtocolGenerator(), new JsonCodecGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratedFixture.Load(run);
        var script = new OperationScript { Error = OutcomeError.Forbidden("Order 7 is not yours") };

        var result = await Call(assembly, "MaskedController_Plain", Context(script, User));

        Assert.Equal(CallStatus.Forbidden, result.Status);
        Assert.Equal("Order 7 is not yours", result.Text);
    }

    // The tool of the same action, called as /mcp calls it, with the script the call left current.
    private static McpSecurityHarness.Answer Tool(string tool)
    {
        var assembly = Built.Value;
        var host = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);
        var built = new McpSecurityHarness.Built(assembly, host, "", "", []);
        return McpSecurityHarness.CallOn(
            built, tool, "{}", User, new McpSecurityHarness.Setup(Instance: new OpenAdmissionStage()));
    }
}
