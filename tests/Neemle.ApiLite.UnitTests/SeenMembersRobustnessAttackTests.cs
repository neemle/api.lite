// Reviewer-authored attack test, admitted unchanged. Provenance: item APIL-57, pass FULL, round 1.
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SeenMembersRobustnessAttackTests
{
    private static readonly GeneratorCompileHarness.Uncompilable NoSuchMember = new(
        "the second row adds a member of a missing type",
        "CS0246 The type or namespace name 'MissingType' could not be found");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Array_condition_does_not_crash_manifest(bool withErrors)
    {
        var source = """
            using System;

            namespace Wire
            {
                public sealed class RootAttribute : Attribute { }

                public sealed class HideAttribute : Attribute
                {
                    public int[] Condition { get; set; }
                        = Array.Empty<int>();
                }

                [Root]
                public sealed class Body
                {
                    [Hide(Condition = new int[] { 1 })]
                    public int Value { get; set; }
                }
            }
            """;

        if (withErrors)
            source += """
                public sealed class Broken
                {
                    public MissingType Value { get; set; }
                }
                """;

        var compilation = GeneratorCompileHarness.Compile(
            "ArrayConditionAttack",
            source,
            GeneratorCompileHarness.PlatformReferences(), doesNotCompile: withErrors ? NoSuchMember : null);

        Assert.Equal(withErrors, compilation.GetDiagnostics()
            .Any(d => d.Severity == DiagnosticSeverity.Error));

        var properties = new BuildProperties(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["build_property.JsonLiteRootAttributes"] =
                    "Wire.RootAttribute",
                ["build_property.JsonLiteIgnoreAttributes"] =
                    "Wire.HideAttribute",
                ["build_property.ApiLiteJson"] = "stj",
            });

        var outcome = GeneratorCompileHarness.Run(
            compilation, properties, new SeenMembersGenerator());

        var result = Assert.Single(outcome.Result.Results);
        Assert.Null(result.Exception);
        Assert.Single(result.GeneratedSources);
    }
}
