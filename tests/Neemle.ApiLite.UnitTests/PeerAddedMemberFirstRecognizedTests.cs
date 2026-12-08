using Xunit;
using static Neemle.ApiLite.Tests.PeerAddedMemberAnalyzerTests;

namespace Neemle.ApiLite.Tests;

// APIL-60: PeerAddedMemberCacheTests.The_first_recognized_condition_of_a_shared_value_wins pins an alias declared
// before Always (json.lite 0.1.1 gives it no meaning). The old row of main, "the first field of a value shared by two
// fields names it, whichever is declared last", is kept here for two fields that BOTH carry a name the codec knows:
// the first of them names the value, the other is never looked at.
[Trait("Layer", "Unit")]
public sealed class PeerAddedMemberFirstRecognizedTests
{
    private const string Ignore = "Wire.HideAlwaysFirstAttribute,Wire.HideNeverFirstAttribute";

    // Two enums that give value 7 to Always and to Never: Always is declared first in one and Never in the other.
    private const string Shapes = """
        namespace Wire
        {
            public enum AlwaysFirst { Always = 7, Never = 7 }
            public enum NeverFirst { Never = 7, Always = 7 }

            [AttributeUsage(AttributeTargets.Property)]
            public sealed class HideAlwaysFirstAttribute(AlwaysFirst condition) : Attribute { }

            [AttributeUsage(AttributeTargets.Property)]
            public sealed class HideNeverFirstAttribute(NeverFirst condition) : Attribute { }
        }
        """;

    [Fact(DisplayName = "a value shared by Always and Never is Always when Always is declared first and Never "
                        + "when Never is, whichever is declared last")]
    public void The_first_of_two_recognized_names_names_the_value()
    {
        var output = Manual(
            Entry("Wire.Body", "Id") + Entry("#ignore", Ignore),
            Shapes,
            "namespace Wire { public partial class Body { public int Id { get; set; } "
            + "[HideAlwaysFirst(AlwaysFirst.Never)] public int A { get; set; } "
            + "[HideNeverFirst(NeverFirst.Always)] public int B { get; set; } } }");

        // A: value 7 is named Always first, so the member is left out of the codec and the manifest needs no entry.
        // B: value 7 is named Never first, so the member stays in the codec: it is the one the analyzer reports.
        var report = Assert.Single(Reports(output));
        Assert.Contains("Wire.Body has public property B that", report.GetMessage());
    }
}
