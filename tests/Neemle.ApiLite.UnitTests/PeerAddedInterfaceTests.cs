using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-52 (rider R1): an interface a peer gives a manifest type adds no wire member, so it is not reported: the
// interface's own properties are not members of the type, and a property the type implements explicitly has no name
// of its own on the wire.
[Trait("Layer", "Unit")]
public sealed class PeerAddedInterfaceTests
{
    private const string Author = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;
        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException();
            }

            public partial class Body { public string? Name { get; set; } }
        }
        """;

    private static IReadOnlyList<Diagnostic> Reports(string peer)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "PeerInterface", Author, GeneratorCompileHarness.PlatformReferences());
        var outcome = GeneratorCompileHarness.Run(
            compilation, BuildProperties.None,
            [new SeenMembersGenerator(), new PeerTestDoubles.TextGenerator(peer)]);
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));
        Assert.Empty(outcome.Output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return PeerAddedMemberAnalyzerTests.Reports(outcome.Output);
    }

    [Fact(DisplayName = "an interface a peer adds, with its property implemented explicitly, is no report")]
    public void An_explicitly_implemented_interface_property_is_silent()
    {
        var reports = Reports(
            "namespace Wire { public partial class Body : IExtra { int IExtra.Extra { get; set; } } "
            + "public interface IExtra { int Extra { get; set; } } }");

        Assert.Empty(reports);
    }

    [Fact(DisplayName = "an interface a peer adds with no member of its own is no report")]
    public void An_interface_without_members_is_silent()
    {
        var reports = Reports(
            "namespace Wire { public partial class Body : IMarker { } public interface IMarker { } }");

        Assert.Empty(reports);
    }

    [Fact(DisplayName = "the same interface implemented by a public property is reported by that property only")]
    public void An_implicit_implementation_is_reported_by_the_property()
    {
        var reports = Reports(
            "namespace Wire { public partial class Body : IExtra { public int Extra { get; set; } } "
            + "public interface IExtra { int Extra { get; set; } } }");

        var report = Assert.Single(reports);
        Assert.Contains("Extra", report.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a base that declares only a name the type already has is no report")]
    public void A_same_name_base_shadow_is_silent()
    {
        var reports = Reports(
            "namespace Wire { public partial class Body : PeerBase { } "
            + "public class PeerBase { public string? Name { get; set; } } }");

        Assert.Empty(reports);
    }
}
