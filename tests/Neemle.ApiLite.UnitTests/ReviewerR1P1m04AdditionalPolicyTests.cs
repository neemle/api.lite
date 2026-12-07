// APIL-60 FULL round 1, exchange P1, finding m-04: reviewer test source placed unchanged (803.6 step 1). Split into
// helpers and a constant afterwards (section 301, method length): every input and every assertion is as placed.
using System;
using System.Collections.Generic;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class JsonLiteAdditionalPolicyTests
{
    private const string NestedSource = """
        #nullable enable
        namespace @event
        {
            public static class Holder
            {
                public sealed class NestedHideAttribute
                    : System.Attribute
                {
                }
            }
        }

        namespace Wire
        {
            [Neemle.ApiLite.McpEnvelope]
            public sealed class Body
            {
                public int Sentinel { get; set; }

                [@event.Holder.NestedHide]
                public string? Secret { get; set; }
            }
        }
        """;

    [Theory]
    [InlineData("event.Holder+NestedHideAttribute", false)]
    [InlineData("@event.Holder+NestedHideAttribute", true)]
    [InlineData("event.Holder.NestedHideAttribute", true)]
    public void Applied_nested_attribute_matches_metadata_name(
        string configured,
        bool written)
    {
        AssertPolicy(NestedSource, configured, written);
    }

    [Theory]
    [InlineData("Never = 5, Always = 5", true)]
    [InlineData("Always = 5, Never = 5", false)]
    public void Recognized_enum_aliases_follow_declaration_order(
        string fields,
        bool written)
    {
        var source = $$"""
        namespace Wire
        {
            public enum Condition
            {
                {{fields}}
            }

            public sealed class HideAttribute
                : System.Attribute
            {
                public Condition Condition { get; set; }
            }

            [Neemle.ApiLite.McpEnvelope]
            public sealed class Body
            {
                public int Sentinel { get; set; }

                [Hide(Condition = Condition.Always)]
                public int Secret { get; set; }
            }
        }
        """;

        AssertPolicy(source, "Wire.HideAttribute", written);
    }

    private static void AssertPolicy(
        string source,
        string configured,
        bool written)
    {
        var run = Generate(source, configured);
        AssertClean(run);
        AssertWriter(run, written);
        AssertManifest(run, written);
    }

    private static GeneratorCompileHarness.Outcome Generate(
        string source,
        string configured)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "AdditionalPolicy",
            source,
            GeneratorCompileHarness.PlatformReferences());

        var properties = new BuildProperties(
            new Dictionary<string, string>
            {
                ["build_property.JsonLiteIgnoreAttributes"] =
                    configured,

                ["build_property.JsonLiteNaming"] =
                    "AsDeclared",
            });

        var run = GeneratorCompileHarness.Run(
            compilation,
            properties,
            new JsonCodecGenerator(),
            new SeenMembersGenerator());

        return run;
    }

    private static void AssertClean(GeneratorCompileHarness.Outcome run)
    {
        Assert.All(
            run.Result.Results,
            result => Assert.Null(result.Exception));

        Assert.DoesNotContain(
            run.Diagnostics,
            diagnostic =>
                diagnostic.Severity ==
                Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }

    private static void AssertWriter(
        GeneratorCompileHarness.Outcome run,
        bool written)
    {
        var writer = JsonLiteWriters.Of(
            run.Text("ApiLite.JsonCodecs.g.cs"),
            "global::Wire.Body");

        Assert.False(writer.Empty);
        Assert.True(writer.Writes("Sentinel"));
        Assert.Equal(written, writer.Writes("Secret"));
        Assert.Equal(written, writer.Names().Contains("Secret"));
    }

    private static void AssertManifest(
        GeneratorCompileHarness.Outcome run,
        bool written)
    {
        var manifest = Assert.Single(
            run.Output.Assembly.GetAttributes(),
            attribute =>
                attribute.AttributeClass?.ToDisplayString() ==
                    "System.Reflection.AssemblyMetadataAttribute"
                && attribute.ConstructorArguments[0].Value as string ==
                    "Neemle.ApiLite.SeenMembers.v1:Wire.Body");

        var listed =
            ((string)manifest.ConstructorArguments[1].Value!)
            .Split(',', StringSplitOptions.RemoveEmptyEntries);

        Assert.Contains("Sentinel", listed);
        Assert.Equal(written, Array.IndexOf(listed, "Secret") >= 0);
    }
}
