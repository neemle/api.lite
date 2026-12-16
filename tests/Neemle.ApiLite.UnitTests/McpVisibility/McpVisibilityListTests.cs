using Xunit;
using static Neemle.ApiLite.Tests.VisibilityCallers;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpVisibilityListTests
{
    public static TheoryData<string, string[]> Callers => new()
    {
        { Anonymous, [Open] },
        { Plain, [Open, Signed] },
        { Granted, [Open, Signed, Guarded] },
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC1] over one Public, one Authenticated and one Permission row an "
                          + "anonymous caller sees 1, a caller without the permission 2 and an authorized one 3")]
    [MemberData(nameof(Callers))]
    public async Task Each_caller_sees_only_what_it_may_call(string caller, string[] expected)
    {
        Assert.Equal(expected, await NamesAsync(Standard(), caller, new Granting()));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC1] a caller whose id is not a Guid is no user: it sees the Public "
                        + "tool only, as the call routine answers it Unauthorized")]
    public async Task A_caller_that_is_no_user_sees_the_public_tool_only()
    {
        Assert.Equal([Open], await NamesAsync(Standard(), NotAGuid, new Granting()));
        Assert.Equal([Open], await NamesAsync(Standard(), "00000000-0000-0000-0000-000000000000", new Granting()));
    }

    public static TheoryData<string, string[]> ThrowingCallers => new()
    {
        { Anonymous, [Open] },
        { Plain, [Open, Signed] },
        { Granted, [Open, Signed] },
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC3] an authorizer that throws omits the permissioned tool, the "
                          + "list still answers, and the exception text is not echoed")]
    [MemberData(nameof(ThrowingCallers))]
    public async Task A_throwing_authorizer_fails_closed(string caller, string[] expected)
    {
        var wire = await ListAsync(Standard(), caller, new Throwing());

        Assert.Equal(expected, NamesOf(wire));
        Assert.DoesNotContain(Throwing.Secret, wire, StringComparison.Ordinal);
        Assert.DoesNotContain("InvalidOperation", wire, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC3] with no authorizer registered the permissioned tool is omitted")]
    public async Task No_authorizer_omits_the_permissioned_tool()
    {
        Assert.Equal([Open, Signed], await NamesAsync(Standard(), Granted, authorizer: null));
    }

    public static TheoryData<bool, bool> BoundRows => new()
    {
        { false, false },
        { true, false },
        { true, true },
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC4] a ResourceBound tool is listed to an authenticated caller and "
                          + "to no anonymous caller, whatever its row says, and the authorizer is never asked")]
    [MemberData(nameof(BoundRows))]
    public async Task A_resource_bound_tool_needs_a_user_and_nothing_else(bool authorize, bool permission)
    {
        var row = new McpGeneratedToolAccess(authorize, permission ? Needed : null, true);
        var counting = new Counting();
        var host = new VisibilityHost(Specs(Open, Bound), Rows((Open, Public), (Bound, row)));

        Assert.Equal([Open], await NamesAsync(host, Anonymous, counting));
        Assert.Equal([Open], await NamesAsync(host, NotAGuid, counting));
        Assert.Equal([Open, Bound], await NamesAsync(host, Plain, counting));
        Assert.Equal(0, counting.Asked);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC5] the list names no tool the credential cannot call, and carries "
                        + "no output schema of one")]
    public async Task A_hidden_tool_leaves_no_name_and_no_schema()
    {
        var anonymous = await ListAsync(Standard(), Anonymous, new Granting());
        var plain = await ListAsync(Standard(), Plain, new Granting());
        var granted = await ListAsync(Standard(), Granted, new Granting());

        Assert.DoesNotContain(Signed, anonymous, StringComparison.Ordinal);
        Assert.DoesNotContain(Guarded, anonymous, StringComparison.Ordinal);
        Assert.DoesNotContain("schema-of-" + Signed, anonymous, StringComparison.Ordinal);
        Assert.DoesNotContain("schema-of-" + Guarded, anonymous, StringComparison.Ordinal);
        Assert.DoesNotContain(Guarded, plain, StringComparison.Ordinal);
        Assert.DoesNotContain("schema-of-" + Guarded, plain, StringComparison.Ordinal);
        Assert.Contains("schema-of-" + Open, anonymous, StringComparison.Ordinal);
        Assert.Contains("schema-of-" + Guarded, granted, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-042][APIL-104 AC8] a host with no ToolAccess row lists every tool, and the bytes equal "
                        + "the rendering of the catalogue itself, for an anonymous caller")]
    public async Task A_host_with_no_rows_lists_every_tool()
    {
        var tools = Specs(Open, Signed, Guarded);
        var host = new VisibilityHost(tools, Rows());
        var schemas = tools.ToDictionary(
            tool => tool.Name, tool => $$"""{"type":"object","title":"schema-of-{{tool.Name}}"}""");

        var wire = await ListAsync(host, Anonymous, authorizer: null);

        Assert.Equal(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"result\":" + McpToolsListJson.Render(tools, schemas) + "}", wire);
    }

    [Fact(DisplayName = "[UC-042][APIL-104 AC8] a tool with no row among tools that have rows is still listed to an "
                        + "anonymous caller")]
    public async Task A_tool_with_no_row_is_listed()
    {
        var host = new VisibilityHost(Specs(Open, Signed, Bare), Rows((Open, Public), (Signed, Authenticated)));

        Assert.Equal([Open, Bare], await NamesAsync(host, Anonymous, new Granting()));
    }
}
