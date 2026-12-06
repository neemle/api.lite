// Provenance: item APIL-60, pass FULL, round 1
using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class KeywordIgnoreContainmentAttackTests
{
    [Fact]
    public void Every_written_member_is_in_the_manifest_with_keyword_namespace()
    {
        var compilation = GeneratorCompileHarness.Compile("KeywordIgnore", """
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
            ["build_property.JsonLiteIgnoreAttributes"] = "@event.HideAttribute",
            ["build_property.JsonLiteNaming"] = "AsDeclared",
        });
        var run = GeneratorCompileHarness.Run(compilation, properties,
            new JsonCodecGenerator(), new SeenMembersGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));

        var codec = GeneratorCompileHarness.Flat(
            run.Text("ApiLite.JsonCodecs.g.cs"));
        Assert.Contains("WritePropertyName(\"Secret\")", codec,
            StringComparison.Ordinal);

        var entry = Assert.Single(run.Output.Assembly.GetAttributes(),
            a => a.AttributeClass?.ToDisplayString()
                    == "System.Reflection.AssemblyMetadataAttribute"
                && a.ConstructorArguments[0].Value as string
                    == "Neemle.ApiLite.SeenMembers.v1:Wire.Body");
        var listed = ((string)entry.ConstructorArguments[1].Value!).Split(',');
        Assert.Contains("Secret", listed);
    }
}
