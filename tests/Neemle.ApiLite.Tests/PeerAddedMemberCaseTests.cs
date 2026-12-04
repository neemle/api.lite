using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.PeerAddedMemberAnalyzerTests;

namespace Neemle.ApiLite.Tests;

// Names are compared as written (ordinal): C# member names and type names that differ only by case are different
// names. A peer-added member next to a manifest member of another case is a member the generators never saw, and a
// manifest key of another case names another type. Round R1 of APIL-52 (tests only).
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberCaseTests
{
    private const string Members = """
        namespace Wire
        {
            public partial class Body
            {
                public int Id { get; set; }
                public int ID { get; set; }
            }
        }
        """;

    // Two types whose names differ only by case, each with the same two members.
    private const string Types = """
        namespace Wire
        {
            public partial class Body
            {
                public int Id { get; set; }
                public int Extra { get; set; }
            }

            public partial class BODY
            {
                public int Id { get; set; }
                public int Extra { get; set; }
            }
        }
        """;

    private const string Rest = """
        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException();
            }

            public partial class Body { public int Id { get; set; } }
        }
        """;

    private static string Ignore => Entry("#ignore", "");

    private static string Named(Diagnostic report) =>
        report.Location.SourceTree!.GetText().ToString(report.Location.SourceSpan);

    [Theory(DisplayName = "a member that differs from a manifest member only by case is reported")]
    [InlineData("Id", "ID")]
    [InlineData("ID", "Id")]
    public void A_member_of_another_case_is_not_the_manifest_member(string listed, string reported)
    {
        var output = Manual(Entry("Wire.Body", listed) + Ignore, Members);

        var report = Assert.Single(Reports(output));
        Assert.Contains("Wire.Body has public property " + reported + " that", report.GetMessage());
    }

    [Fact(DisplayName = "a peer generator that adds ID next to the source's Id is reported")]
    public void A_peer_added_member_of_another_case_is_reported()
    {
        var compilation = Manual("", Rest);
        var outcome = PeerTestDoubles.Run(
            compilation, BuildProperties.None, new PeerMember("Wire", "Body", "ID"),
            PeerTestDoubles.DefaultHintName, new SeenMembersGenerator());
        Assert.All(outcome.Result.Results, r => Assert.Null(r.Exception));

        Assert.Equal("Id", Seen(outcome.Output, "Wire.Body"));
        var report = Assert.Single(Reports(outcome.Output));
        Assert.Contains("Wire.Body has public property ID that", report.GetMessage());
    }

    [Fact(DisplayName = "a manifest key of another case names another type: only the type of that name is diffed")]
    public void A_key_of_another_case_does_not_match_the_type()
    {
        var output = Manual(Entry("Wire.BODY", "Id") + Ignore, Types);

        var report = Assert.Single(Reports(output));
        Assert.Equal("BODY", Named(report));
        Assert.Contains("Wire.BODY has public property Extra that", report.GetMessage());
    }

    [Fact(DisplayName = "a manifest whose only key differs from the type's name by case leaves the type silent")]
    public void A_key_that_differs_only_by_case_matches_nothing()
    {
        Assert.Empty(Reports(Manual(Entry("wire.body", "Id") + Ignore, Types)));
        Assert.Empty(Reports(Manual(Entry("Wire.body", "Id") + Entry("Wire.bODY", "Id") + Ignore, Types)));
    }

    [Fact(DisplayName = "two manifest keys that differ only by case are two entries, each for its own type")]
    public void Keys_of_two_cases_are_two_entries()
    {
        var manifest = Entry("Wire.Body", "Id") + Entry("Wire.BODY", "Id,Extra") + Ignore;

        var report = Assert.Single(Reports(Manual(manifest, Types)));
        Assert.Equal("Body", Named(report));
        Assert.Contains("Wire.Body has public property Extra that", report.GetMessage());
    }
}
