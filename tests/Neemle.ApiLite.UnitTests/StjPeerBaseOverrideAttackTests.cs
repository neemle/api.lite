// Provenance: APIL-60, FULL, round 3 (cut diff), exchange E1. Proposed unchanged by the reviewer.
using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class StjPeerBaseOverrideAttackTests
{
    [Fact]
    public void Stj_reports_override_when_peer_adds_its_base_too()
    {
        const string source = """
            using Neemle.ApiLite;
            using System.Text.Json.Serialization;

            namespace Wire
            {
                public class Parent
                {
                    [JsonIgnore]
                    public virtual int Value { get; set; }
                }

                [McpEnvelope]
                public partial class Body
                {
                    public int Id { get; set; }
                }
            }
            """;
        const string peer = """
            namespace Wire
            {
                public partial class Body : Parent
                {
                    public override int Value { get; set; }
                }
            }
            """;

        var compilation = GeneratorCompileHarness.Compile(
            "StjPeerBaseOverrideAttack", source, GeneratorCompileHarness.PlatformReferences());
        var properties = new BuildProperties(new Dictionary<string, string>
        {
            ["build_property.ApiLiteJson"] = "stj",
        });
        var run = GeneratorCompileHarness.Run(
            compilation, properties,
            new SeenMembersGenerator(),
            new PeerTestDoubles.TextGenerator(peer));

        Assert.All(run.Result.Results, result => Assert.Null(result.Exception));
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);

        var diagnostics = PeerTestDoubles.Analyze(run.Output, new PeerAddedMemberAnalyzer());
        Assert.DoesNotContain(diagnostics, d => d.Id == "AD0001");
        Assert.Contains(diagnostics, d =>
            d.Id == PeerAddedMemberAnalyzer.Id && d.GetMessage().Contains("Value"));
    }
}
