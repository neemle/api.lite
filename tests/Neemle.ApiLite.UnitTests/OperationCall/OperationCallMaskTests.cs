using System.Reflection;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.OperationCallFixture;

namespace Neemle.ApiLite.Tests;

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
        + "on the call as on MCP")]
    [InlineData("Plain", OutcomeErrorKind.NotFound, "Order 7 is not here", "No such order")]
    [InlineData("Plain", OutcomeErrorKind.Forbidden, "Order 7 is not yours", "No such order")]
    [InlineData("Entry", OutcomeErrorKind.NotFound, "No such entry", "No such entry")]
    [InlineData("Entry", OutcomeErrorKind.Forbidden, "No such entry", "No such entry")]
    [InlineData("Entry", OutcomeErrorKind.Forbidden, "Not yours", "No such order")]
    [InlineData("Published", OutcomeErrorKind.Forbidden, "Order is Closed", "No such order")]
    [InlineData("Both", OutcomeErrorKind.NotFound, "No such entry", "No such entry")]
    [InlineData("Both", OutcomeErrorKind.NotFound, "Gone", "No such order")]
    public async Task A_masked_refusal_answers_as_its_tool(
        string action, OutcomeErrorKind kind, string message, string text)
    {
        var (result, tool) = await Answered(action, new OutcomeError(kind, message));

        Assert.Equal(CallStatus.NotFound, result.Status);
        Assert.Equal(text, result.Text);
        Assert.Null(result.Value);
        Assert.True(tool.IsError);
        Assert.Equal(text, tool.Text);
        Assert.Null(tool.Kind);
    }

    [Theory(DisplayName = "[APIL-237 AC5] another failure and a published refusal of a masked action pass through, "
        + "on the call as on MCP")]
    [InlineData("Plain", OutcomeErrorKind.Validation, "Too many", CallStatus.BadRequest, "validation")]
    [InlineData("Plain", OutcomeErrorKind.Conflict, "Taken", CallStatus.Conflict, "conflict")]
    [InlineData("Published", OutcomeErrorKind.Forbidden, "Order is closed", CallStatus.Forbidden, "forbidden")]
    [InlineData("Published", OutcomeErrorKind.NotFound, "Order is locked", CallStatus.NotFound, "notFound")]
    [InlineData("Both", OutcomeErrorKind.Forbidden, "Order is closed", CallStatus.Forbidden, "forbidden")]
    public async Task A_passed_failure_answers_as_its_tool(
        string action, OutcomeErrorKind kind, string message, CallStatus status, string toolKind)
    {
        var (result, tool) = await Answered(action, new OutcomeError(kind, message));

        Assert.Equal(status, result.Status);
        Assert.Equal(message, result.Text);
        Assert.Null(result.Value);
        Assert.True(tool.IsError);
        Assert.Equal(message, tool.Text);
        Assert.Equal(toolKind, tool.Kind);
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

    private static async Task<(CallResult Result, McpSecurityHarness.Answer Tool)> Answered(
        string action, OutcomeError error)
    {
        var script = new OperationScript { Error = error };

        var result = await Call(Built.Value, "MaskedController_" + action, Context(script, User));

        return (result, Tool("m." + action.ToLowerInvariant()));
    }

    private static McpSecurityHarness.Answer Tool(string tool)
    {
        var assembly = Built.Value;
        var host = Assert.Single(ApiLiteRegistry.McpHosts, h => h.Assembly == assembly.GetName().Name);
        var built = new McpSecurityHarness.Built(assembly, host, "", "", []);
        return McpSecurityHarness.CallOn(
            built, tool, "{}", User, new McpSecurityHarness.Setup(Instance: new OpenAdmissionStage()));
    }
}
