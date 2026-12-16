namespace Neemle.ApiLite.Tests;

internal static class BareSource
{
    private const string RestRoutes = """
        [ApiController]
        public sealed class %Key%BareController
        {
            private static Task<IResult> Seen(HttpContext ctx) =>
                Task.FromResult(Results.Text("ran:" + %Facts%.Of(ctx).Describe(), "text/plain"));

            [Authorize] [Get("root/{%Root%}")]
            public Task<IResult> Root(Guid %Root%, HttpContext ctx) => Seen(ctx);
            [Authorize] [RequirePermission("p.read")] [Get("perm/{%Root%}")]
            public Task<IResult> Perm(Guid %Root%, HttpContext ctx) => Seen(ctx);
            [Authorize] [Get("plain")]
            public Task<IResult> Plain(HttpContext ctx) => Seen(ctx);
        }
        """;

    private const string McpTools = """
        namespace %Key%Mcp
        {
            public sealed record Thing(Guid Id, string Name);

            public static class ThingView
            {
                public static string Render(Thing thing) => thing.Name;
            }

            [System.Text.Json.Serialization.JsonSerializable(typeof(Thing))]
            public sealed class ThingJson() : System.Text.Json.Serialization.JsonSerializerContext(null)
            {
                public static ThingJson Default { get; } = new();

                protected override System.Text.Json.JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override System.Text.Json.Serialization.Metadata.JsonTypeInfo? GetTypeInfo(Type type) => null;

                public System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing> Thing =>
                    (System.Text.Json.Serialization.Metadata.JsonTypeInfo<Thing>)
                        System.Text.Json.JsonSerializerOptions.Default.GetTypeInfo(typeof(Thing));
            }

            public static class Act
            {
                public static int Ran;

                public static Task<Outcome<Thing>> Run()
                {
                    Ran++;
                    return Task.FromResult(Outcome<Thing>.Ok(new Thing(Guid.Empty, "ran")));
                }
            }

            [McpToolHost]
            public partial class %Key%Host : McpHost;

            [Authorize]
            public class %Key%Tools
            {
                [McpTool("root", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> Root(Guid %Root%) => Act.Run();

                [RequirePermission("p.read")]
                [McpTool("perm", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> Perm(Guid %Root%) => Act.Run();

                [McpTool("plain", Description = "d", %Tool%)]
                public Task<Outcome<Thing>> Plain() => Act.Run();
            }
        }
        """;

    private const string Tool = "Mask = \"Masked\", View = typeof(ThingView), Serialized = typeof(ThingJson)";

    internal static string Rest(HostShape shape) =>
        HostSource.Fill(ModelRestHosts.Usings + HostSource.Types + RestRoutes, shape, false);

    internal static string Mcp(HostShape shape) =>
        HostSource.Fill(ModelRestHosts.Usings + HostSource.Types + McpTools, shape, false)
            .Replace("%Tool%", Tool, StringComparison.Ordinal);
}
