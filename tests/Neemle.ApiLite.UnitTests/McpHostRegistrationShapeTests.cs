using System.Text.RegularExpressions;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

// APIL-27 FULL round 1 (B01, B06): the registration record keeps its three-argument constructor, and an admission
// stage the host binds itself is a start-up need of its MCP tools as it is of its REST actions.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpHostRegistrationShapeTests
{
    [Fact(DisplayName = "[APIL-27][B01] ApiLiteMcpHostRegistration still has the three-argument constructor of the "
        + "previous release, and it declares no requirement")]
    public void The_three_argument_constructor_is_kept()
    {
        var constructor = typeof(ApiLiteMcpHostRegistration).GetConstructor(
            [typeof(string), typeof(string), typeof(Func<IServiceProvider, McpHost>)]);

        Assert.NotNull(constructor);
        Func<IServiceProvider, McpHost> create = _ => null!;
        var registration = (ApiLiteMcpHostRegistration)constructor.Invoke(["a", "h", create]);
        Assert.Null(registration.Requires);
    }

    private const string Stage = """
        public sealed class AltStage : IAdmissionStage
        {
            public ValueTask<bool> AdmitAsync(Microsoft.AspNetCore.Http.HttpContext ctx) => ValueTask.FromResult(true);
        }

        public class T
        {
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("t.open", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> Open() => Act.Run();
        }
        """;

    private static string Registration(string? stage)
    {
        // Without the denial audit: a project that declares one needs its service in every host (APIL-111).
        var source = Regex.Replace(DeclaredVariant(Stage), @"\[assembly: ApiLiteDenialAudit\([^\]]*\]", "");
        var compilation = GeneratorCompileHarness.Compile(
            "Sec" + Guid.NewGuid().ToString("N"), source,
            GeneratorCompileHarness.PlatformReferencesWith(
                new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.UnitTests.dll" }
                    .Select(f => Path.Combine(AppContext.BaseDirectory, f))), uniqueName: false);
        var options = new Dictionary<string, string>();
        if (stage is not null) options["build_property.ApiLiteAdmissionStage"] = stage;
        var run = GeneratorCompileHarness.Run(
            compilation, new BuildProperties(options), new McpToolGenerator(), new RegistrationGenerator());
        return run.Text(RegistrationGenerator.McpHint);
    }

    [Fact(DisplayName = "[SEC][APIL-27][B06] a bound admission stage is a start-up need of every MCP tool, naming the "
        + "tool; the default stage, which AddApiLite registers, is not")]
    public void A_bound_stage_is_a_start_up_need()
    {
        var bound = Registration("Sec.AltStage");
        var defaults = Registration(null);

        Assert.Contains("typeof(global::Sec.AltStage)", bound, StringComparison.Ordinal);
        Assert.Contains("T.Open (MCP tool t.open)", bound, StringComparison.Ordinal);
        Assert.DoesNotContain("ApiLiteRequirement", defaults, StringComparison.Ordinal);
    }
}
