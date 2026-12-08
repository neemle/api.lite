// Provenance: APIL-60, FULL, round 3 (cut diff), exchange E1. Proposed unchanged by the reviewer.
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class StjConfiguredIgnoreAttackTests
{
    private const string Source = """
        using Neemle.ApiLite;
        namespace Wire
        {
            public sealed class HideAttribute : System.Attribute { }

            [McpEnvelope]
            public partial class Body
            {
                public int Id { get; set; }
            }
        }
        """;

    [Fact]
    public void Stj_reports_peer_member_with_a_jsonlite_only_ignore_attribute()
    {
        var run = Generate();

        Assert.All(run.Result.Results, result => Assert.Null(result.Exception));
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

        var diagnostics = PeerTestDoubles.Analyze(run.Output, new PeerAddedMemberAnalyzer());
        Assert.DoesNotContain(diagnostics, d => d.Id == "AD0001");
        Assert.Contains(diagnostics, d =>
            d.Id == PeerAddedMemberAnalyzer.Id && d.GetMessage().Contains("Extra"));
    }

    private static GeneratorCompileHarness.Outcome Generate()
    {
        var compilation = GeneratorCompileHarness.Compile(
            "StjConfiguredIgnoreAttack", Source, GeneratorCompileHarness.PlatformReferences());
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLiteJson"] = "stj",
            ["build_property.JsonLiteIgnoreAttributes"] = "Wire.HideAttribute",
        });
        return PeerTestDoubles.Run(
            compilation, properties,
            new PeerMember("Wire", "Body", "Extra", Attribute: "[Wire.Hide]"),
            others: new SeenMembersGenerator());
    }
}
