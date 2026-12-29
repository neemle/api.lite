using System.Text.RegularExpressions;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class PublicToolEmissionTests
{
    private const string Host = """
        [McpToolHost]
        public partial class WhoMcp : McpHost;
        """;

    private const string Scope = @"usingvar__actor=\(?__uid==[\w:.]*Guid\.Empty\)?\?"
        + @"\(global::System\.IDisposable\?\)null:global::Actor\.EnterUser\(__uid\);";

    private static readonly Lazy<string> Emitted = new(() =>
    {
        var source = ModelRestHosts.Usings + PublicToolDeclarations.Audit + PublicToolDeclarations.Types + Host;
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("PublicTools", source, references),
            new BuildProperties(new Dictionary<string, string>
            {
                ["build_property.ApiLiteActorEnter"] = "global::Actor.EnterUser",
            }),
            new McpToolGenerator());
        EndpointRuntimeHarness.AssertNoErrors("generator", run.Diagnostics);
        return run.Text("ApiLite.McpTools.g.cs");
    });

    [Theory(DisplayName = "[SEC][UC-010] a public tool opens the actor scope for a GUID user only, and one that "
        + "records the actor refuses a subject that is not a GUID before the scope")]
    [InlineData("open.read", false)]
    [InlineData("open.write", true)]
    [InlineData("open.refused", true)]
    public void A_public_tool_invents_no_user(string tool, bool records)
    {
        var wrapper = McpSecurityHarness.Wrapper(Emitted.Value, McpToolGenerator.MethodName(tool));

        Assert.Matches(Scope, GeneratorCompileHarness.Unspaced(wrapper));
        var refusal = wrapper.IndexOf("__pat.UserId", StringComparison.Ordinal);
        Assert.Equal(records, refusal >= 0);
        Assert.Equal(records, wrapper.Contains(CurrentUserRefusal.Text, StringComparison.Ordinal));
        Assert.True(refusal < wrapper.IndexOf("__actor", StringComparison.Ordinal));
    }
}
