using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class WireShapeEnumNameTests
{
    private const string Types = """
        public enum State
        {
            NotStarted,
            [JsonStringEnumMemberName("in-progress")] InProgress,
            [JsonStringEnumMemberName("stj"), Neemle.JsonLite.JsonLiteName("lite")] Both,
            [JsonStringEnumMemberName("never-written")] Running = InProgress,
        }
        public sealed record Job(State State);
        """;

    private const string Actions = """
        [Post("job")] public Task<Outcome<Job>> Run(Job body) => null!;
        """;

    [Fact(DisplayName = "[APIL-268] AC4 each enum member carries the name the codec writes: json.lite's attribute, "
        + "then System.Text.Json's, then the C# name, and an alias that of its value")]
    public void A_member_carries_its_name_in_json()
    {
        var shape = WireShapeFixture.Read(WireFactsFixture.Compile(Types, Actions), "Run");

        var members = Assert.Single(shape.Enums).Members;

        Assert.Equal(
            ["NotStarted=NotStarted", "InProgress=in-progress", "Both=lite", "Running=in-progress"],
            members.Select(member => member.Name + "=" + member.JsonName));
    }
}
