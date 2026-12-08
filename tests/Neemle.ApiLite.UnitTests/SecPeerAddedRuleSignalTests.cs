using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Rulebook 701.4, input validation gap: a validation rule on a property another generator ADDS to a body type is
// invisible to the validators (they read the compilation before any generator ran), so the value is accepted
// unchecked. The warning is the only signal (UC-021, OQ-011): it must be reported, once, naming the property.
[Trait("Layer", "Unit")]
public sealed class SecPeerAddedRuleSignalTests
{
    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Validation;

        namespace Wire
        {
            public partial class Body
            {
                [Required] public string? Name { get; set; }
            }

            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                public Task<IResult> Go(Body body) => throw new NotImplementedException();
            }
        }
        """;

    private static readonly PeerMember Peer =
        new("Wire", "Body", "Code", "string", "[Neemle.ApiLite.Validation.Required]");

    [Fact(DisplayName = "[SEC][UC-021] a [Required] property a peer generator adds to a body type is NOT checked by "
                        + "the validator, and exactly one APILITE031 warning names it: the warning is the only signal")]
    public void A_peer_added_required_property_is_unchecked_and_reported_once()
    {
        var compilation = Compile("SecPeer");

        var run = PeerTestDoubles.Run(
            compilation, BuildProperties.None, Peer, PeerTestDoubles.DefaultHintName,
            new SeenMembersGenerator(), new ValidationGenerator(), new ApiGenerator());

        var generated = string.Concat(run.Output.SyntaxTrees.Select(t => t.ToString()));
        Assert.Contains("Name is required", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("Code is required", generated, StringComparison.Ordinal);
        var reports = PeerTestDoubles.Analyze(run.Output, new PeerAddedMemberAnalyzer());
        var report = Assert.Single(reports, d => d.Id == "APILITE031");
        Assert.Equal(DiagnosticSeverity.Warning, report.Severity);
        Assert.Contains("Code", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-021] with no peer the same body is reported by nothing, so the warning above is "
                        + "caused by the peer's member")]
    public void A_peer_free_build_reports_nothing()
    {
        var compilation = Compile("SecNoPeer");

        var run = GeneratorCompileHarness.Run(
            compilation, new SeenMembersGenerator(), new ValidationGenerator(), new ApiGenerator());

        Assert.Empty(PeerTestDoubles.Analyze(run.Output, new PeerAddedMemberAnalyzer()));
    }

    private static CSharpCompilation Compile(string name) =>
        GeneratorCompileHarness.Compile(name, Source, GeneratorCompileHarness.PlatformReferences());
}
