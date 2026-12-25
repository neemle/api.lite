// Provenance: APIL-136 FULL round 1 (reviewer-proposed, placed unchanged).
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PrivateToolEmissionTests
{
    private const string Source = """
        public sealed record PrivateRow(string Name);

        public static class PrivateRowView
        {
            public static string Render(PrivateRow row)
                => row.Name;
        }

        public sealed class PrivateController
        {
            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool(
                "private.read",
                Description = "read",
                Mask = "Unavailable",
                View = typeof(PrivateRowView))]
            public Task<Outcome<PrivateRow>> Read(
                [CurrentUser] Guid userId)
                => Task.FromResult(
                    Outcome<PrivateRow>.Ok(
                        new PrivateRow("read")));
        }

        [McpToolHost]
        public partial class PrivateMcp : McpHost;
        """;

    [Fact(DisplayName = "[SEC][UC-031] a private tool's wrapper tells an unreadable subject from a missing user")]
    public void Private_wrapper_distinguishes_validation_from_authentication()
    {
        var references =
            GeneratorCompileHarness.PlatformReferencesWith(
                [
                    Path.Combine(
                        AppContext.BaseDirectory,
                        "Neemle.ApiLite.Runtime.dll")
                ]);

        var compilation = GeneratorCompileHarness.Compile(
            "PrivateTools",
            ModelRestHosts.Usings + Source,
            references);

        var run = GeneratorCompileHarness.Run(
            compilation,
            BuildProperties.None,
            new McpToolGenerator());

        EndpointRuntimeHarness.AssertNoErrors(
            "generator",
            run.Diagnostics);

        var wrapper = McpSecurityHarness.Wrapper(
            run.Text("ApiLite.McpTools.g.cs"),
            McpToolGenerator.MethodName("private.read"));

        Assert.Contains("Unauthorized", wrapper);

        Assert.Contains(
            CurrentUserRefusal.Text,
            wrapper);
    }
}
