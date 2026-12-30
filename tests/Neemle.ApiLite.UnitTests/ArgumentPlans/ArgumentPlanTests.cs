using Microsoft.CodeAnalysis.CSharp;
using Neemle.ApiLite.Generator;
using Xunit;
using Demand = Neemle.ApiLite.Generator.ArgumentDemand;
using Role = Neemle.ApiLite.Generator.ArgumentRole;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ArgumentPlanTests
{
    private static readonly CSharpCompilation Compiled = ArgumentPlanFixture.Compile();

    private static ArgumentPlan.Entry[] Entries(string action) =>
        [.. ArgumentPlanFixture.Read(Compiled, action).Entries];

    [Fact(DisplayName = "[APIL-220] AC2 [CurrentUser], [CurrentPat] and the CancellationToken are roles in the plan, "
        + "each at its place, and only the other parameter is a sent argument")]
    public void Framework_parameters_are_roles()
    {
        (Role, string)[] expected =
            [(Role.Caller, "user"), (Role.Scalar, "name"), (Role.Pat, "pat"), (Role.Token, "abort")];

        Assert.Equal(expected, Entries("Framework").Select(x => (x.Role, x.Slot)));
    }

    [Fact(DisplayName = "[APIL-220] a parameter is one entry, with its role, default name, type and marks")]
    public void A_parameter_is_one_entry()
    {
        (Role, string, string, bool, bool)[] expected =
            [
                (Role.Scalar, "id", "System.Guid", true, false),
                (Role.Scalar, "maybe", "System.Guid?", false, true),
                (Role.Scalar, "count", "int", true, false),
                (Role.Scalar, "text", "string?", false, true),
                (Role.ThreeState, "owner", "Neemle.ApiLite.Clearable<System.Guid>", false, false),
                (Role.ThreeState, "quota", "Neemle.ApiLite.StrictNumeric<int>", false, false),
                (Role.Set, "tags", "System.Collections.Generic.IReadOnlyList<string>", false, false),
                (Role.Set, "ids", "System.Collections.Generic.List<System.Guid>?", false, true),
                (Role.ShapeSet, "lines", "System.Collections.Generic.IReadOnlyList<Planned.Line>", false, false),
            ];

        var entries = Entries("Scalars");

        Assert.Equal(expected, entries.Select(x => (x.Role, x.Name, x.Type, x.Required, x.Nullable)));
        Assert.All(entries, x => Assert.Equal((x.Name, (string?)null, Demand.None), (x.Slot, x.Member, x.Demand)));
        Assert.Equal(Enumerable.Range(0, entries.Length), entries.Select(x => x.Ordinal));
    }

    [Fact(DisplayName = "[APIL-220] a body parameter is one entry for each member, in the order of the constructor, "
        + "with the member it fills")]
    public void A_body_is_one_entry_per_member()
    {
        (Role, int, string, string, string?)[] expected =
            [
                (Role.Scalar, 0, "key", "key", null),
                (Role.Scalar, 1, "draft.Title", "title", "Title"),
                (Role.Scalar, 1, "draft.Reason", "reason", "Reason"),
                (Role.Set, 1, "draft.Ids", "ids", "Ids"),
                (Role.ThreeState, 1, "draft.Rank", "rank", "Rank"),
                (Role.Map, 1, "draft.Fields", "fields", "Fields"),
                (Role.Scalar, 1, "draft.Note", "note", "Note"),
                (Role.Set, 1, "draft.Tags", "tags", "Tags"),
                (Role.ShapeSet, 1, "draft.Lines", "lines", "Lines"),
            ];

        Assert.Equal(expected, Entries("Body").Select(x => (x.Role, x.Ordinal, x.Slot, x.Name, x.Member)));
    }

    [Fact(DisplayName = "[APIL-220] a member carries what it demands, its marks, its validation rules and its "
        + "[ApiParam]")]
    public void A_member_carries_its_marks_and_rules()
    {
        (bool, bool, Demand)[] expected =
            [
                (true, false, Demand.None), (false, true, Demand.Marked), (false, false, Demand.List),
                (false, false, Demand.None), (false, true, Demand.None), (false, true, Demand.None),
                (false, true, Demand.Marked), (false, false, Demand.List),
            ];

        var members = Entries("Body").Where(x => x.Member is not null).ToArray();

        Assert.Equal(expected, members.Select(x => (x.Required, x.Nullable, x.Demand)));
        Assert.All(members, x => Assert.True(x.Validated));
        Assert.Equal(["required", "maxLength"], members[0].Rules.Select(x => x.Kind));
        Assert.Equal("free words", members.Single(x => x.Name == "note").Doc!.Description);
    }

    [Fact(DisplayName = "[APIL-220] under ApiLiteJson=stj the json.lite marker demands nothing")]
    public void The_json_path_decides_what_a_marker_demands()
    {
        var stj = new McpToolGenerator(ApiLiteBindings.Default with { Json = ApiLiteBindings.JsonStj });

        var entries = ArgumentPlanFixture.Read(Compiled, "Body", stj).Entries;

        Assert.Equal(Demand.Marked, entries.Single(x => x.Name == "reason").Demand);
        Assert.Equal(Demand.None, entries.Single(x => x.Name == "tags").Demand);
    }

    [Theory(DisplayName = "[APIL-220] the plan ends at the first parameter or member it cannot take")]
    [InlineData("Refused", "before address", "parameter 'address' is System.Uri, which is neither")]
    [InlineData("Member", "before broken.Title broken.Address", "parameter 'broken' is the body shape Planned.Broken")]
    [InlineData("Tokens", "first second", "the action declares more than one CancellationToken parameter")]
    public void The_plan_ends_at_the_first_refusal(string action, string slots, string refusal)
    {
        var entries = Entries(action);

        Assert.Equal(slots.Split(' '), entries.Select(x => x.Slot));
        Assert.Equal(Role.Refused, entries[^1].Role);
        Assert.StartsWith(refusal, entries[^1].Refusal, StringComparison.Ordinal);
        Assert.All(entries[..^1], x => Assert.Null(x.Refusal));
    }
}
