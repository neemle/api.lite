using Microsoft.Extensions.DependencyInjection;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

internal static class RuntimeFixture
{
    private const string Tools = """
        public class VisTools
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("vis.open", Description = "open", Mask = "Masked answer",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Open(string text) => Act.Run();

            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("vis.signed", Description = "signed", Mask = "Masked answer",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Signed(string text) => Act.Run();

            [RequirePermission("items.write")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("vis.guarded", Description = "guarded", Mask = "Masked answer",
                View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Guarded(string text) => Act.Run();
        }
        """;

    private static readonly Lazy<Built> Shared = new(() => Compile(DeclaredVariant(Tools), loaded: true));

    internal const string Valid = """{"text":"x"}""";

    internal const string Malformed = """{"unknownArgument":true}""";

    internal static ApiLiteMcpHostRegistration Registration => Shared.Value.Registration;

    internal static void Declared(IServiceCollection services)
    {
        services.AddSingleton<McpSecurityFixtures.DeclaredAccess>();
        services.AddSingleton<McpSecurityFixtures.DeclaredAudit>();
    }
}
