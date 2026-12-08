using System;
using System.Collections.Generic;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (Neemle.JsonLite 0.1.1): the codec compares a configured ignore attribute name with the RAW metadata name of
// the attribute class (Planner.MetadataName), so an attribute in a namespace named like a keyword is selected by
// event.HideAttribute and not by @event.HideAttribute (0.1.0-pre.6 compared the escaped spelling). The manifest, the
// analyzer and the schema read the same name through SymbolNames.CodecName, so they skip the same members.
[Trait("Layer", "Unit")]
public sealed class JsonLiteAttributeNameSpellingTests
{
    // The attribute class in a namespace named like a keyword, nested and plain, and the member it is written on.
    private const string Source = """
        namespace @event
        {
            public sealed class HideAttribute : System.Attribute { }
            public static class Holder { public sealed class NestedHideAttribute : System.Attribute { } }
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
        """;

    [Theory(DisplayName = "the codec, the manifest and the name the generators compare agree on a keyword-namespace "
                          + "attribute: the raw name selects it, the escaped spelling does not")]
    [InlineData("event.HideAttribute", false)]
    [InlineData("@event.HideAttribute", true)]
    [InlineData("event.Holder+NestedHideAttribute", true)]
    public void The_raw_metadata_name_selects_the_attribute(string configured, bool written)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "AttributeSpelling", Source, GeneratorCompileHarness.PlatformReferences());
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.JsonLiteIgnoreAttributes"] = configured,
            ["build_property.JsonLiteNaming"] = "AsDeclared",
        });
        var run = GeneratorCompileHarness.Run(
            compilation, properties, new JsonCodecGenerator(), new SeenMembersGenerator());
        Assert.All(run.Result.Results, r => Assert.Null(r.Exception));

        var codec = GeneratorCompileHarness.Flat(run.Text("ApiLite.JsonCodecs.g.cs"));
        Assert.Equal(written, codec.Contains("WritePropertyName(\"Secret\")", StringComparison.Ordinal));

        var entry = Assert.Single(run.Output.Assembly.GetAttributes(),
            a => a.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute"
                && a.ConstructorArguments[0].Value as string == "Neemle.ApiLite.SeenMembers.v1:Wire.Body");
        var listed = ((string)entry.ConstructorArguments[1].Value!).Split(',');
        Assert.Equal(written, Array.IndexOf(listed, "Secret") >= 0);
    }

    [Fact(DisplayName = "the name the generators compare is the metadata name, for a plain, nested, generic and "
                        + "keyword-namespace type alike")]
    public void The_codec_name_is_the_metadata_name()
    {
        var compilation = GeneratorCompileHarness.Compile("NamesAreOne", """
            namespace @event { public static class Holder { public sealed class HideAttribute<T> { } } }
            namespace Outer.Inner { public sealed class Box<T> { public sealed class Nested<U, V> { } } }
            public sealed class Plain { }
            """, GeneratorCompileHarness.PlatformReferences());

        string[] names =
            ["Plain", "Outer.Inner.Box`1", "Outer.Inner.Box`1+Nested`2", "event.Holder+HideAttribute`1"];
        foreach (var name in names)
        {
            var type = compilation.GetTypeByMetadataName(name)!;
            Assert.Equal(name, SymbolNames.CodecName(type));
            Assert.Equal(SymbolNames.MetadataName(type), SymbolNames.CodecName(type));
        }
    }
}
