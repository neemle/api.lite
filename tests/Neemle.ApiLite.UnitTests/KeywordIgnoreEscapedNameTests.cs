// Provenance: APIL-60, DEV round 1 (companion row of KeywordIgnoreContainmentAttackTests, FULL round 1, F2): an ignore
// attribute in a keyword namespace is matched the way the codec matches it, so the name that selects it for the codec
// selects it for the manifest too, and the name that does not select it selects neither. Since Neemle.JsonLite 0.1.1
// the codec compares the raw metadata name (event.HideAttribute); 0.1.0-pre.6 compared the escaped spelling.

using System;
using System.Collections.Generic;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class KeywordIgnoreEscapedNameTests
{
    [Theory]
    [InlineData("@event.HideAttribute", true)]
    [InlineData("event.HideAttribute", false)]
    public void Codec_and_manifest_agree_on_a_member_ignored_by_an_attribute_in_a_keyword_namespace(
        string configured, bool written)
    {
        var compilation = GeneratorCompileHarness.Compile("KeywordIgnoreEscaped", """
            namespace @event
            {
                public sealed class HideAttribute : System.Attribute { }
            }
            namespace Wire
            {
                [Neemle.ApiLite.McpEnvelope]
                public sealed class Body
                {
                    public int Sentinel { get; set; }
                    [@event.Hide] public string? Secret { get; set; }
                }
            }
            """, GeneratorCompileHarness.PlatformReferences());
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteIgnoreAttributes"] = configured,
            ["build_property.JsonLiteNaming"] = "AsDeclared",
        });
        var run = GeneratorCompileHarness.Run(compilation, properties,
            new JsonCodecGenerator(), new SeenMembersGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));

        var codec = GeneratorCompileHarness.Flat(run.Text("ApiLite.JsonCodecs.g.cs"));
        Assert.Equal(written, codec.Contains("WritePropertyName(\"Secret\")", StringComparison.Ordinal));

        var entry = Assert.Single(run.Output.Assembly.GetAttributes(),
            a => a.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute"
                && a.ConstructorArguments[0].Value as string == "Neemle.ApiLite.SeenMembers.v1:Wire.Body");
        var listed = ((string)entry.ConstructorArguments[1].Value!).Split(',');
        Assert.Equal(written, Array.IndexOf(listed, "Secret") >= 0);
    }
}
