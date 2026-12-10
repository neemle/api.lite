using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-190 AC1 and AC3 at runtime: the declared method is awaited once after the outcome check, before the answer,
// with its parameters bound by name from the row the tool produced; a refused or failed outcome writes no audit.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class WriteAuditRuntimeTests
{
    private static readonly Guid RowId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid RowOrg = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private static WriteAuditHosts.Session Start(bool audit = true) =>
        new(WriteAuditHosts.Shared.Value, audit);

    private static string Row(Guid entity, string kind, string action, Guid org, int project) =>
        $"audit:{WriteAuditHosts.Session.Caller}:{kind}:{entity}:{action}:o={org};p={project}";

    [Fact(DisplayName = "a successful write files one row through the declared method: parameters bound by name from "
        + "the caller, the two words of Audit and the row's own members, though the method takes them reordered")]
    public void A_successful_write_files_its_row()
    {
        var session = Start();

        var answer = session.Call("w.create");

        Assert.Equal("done", answer.Text);
        Assert.False(answer.IsError);
        Assert.Equal([Row(RowId, "item", "created", RowOrg, 7)], session.Rows);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "the row is present when the call answers, though the audit method finishes later")]
    public void The_audit_call_is_awaited()
    {
        var session = Start();

        var answer = session.Call("w.create");

        Assert.Equal("done", answer.Text);
        Assert.Single(session.Rows);
    }

    [Fact(DisplayName = "the row is filed after the access question and after the action")]
    public void The_row_comes_after_the_action()
    {
        var session = Start();

        session.Call("w.create");

        Assert.Equal($"reach:org:{WriteAuditHosts.Session.Org}", session.Entries[0]);
        Assert.StartsWith("audit:", session.Entries[^1], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a StampFrom path that steps into the OK value names the row there")]
    public void A_path_names_the_row_it_lands_on()
    {
        var session = Start();

        session.Call("w.nested");

        Assert.Equal([Row(RowId, "item", "moved", RowOrg, 7)], session.Rows);
    }

    [Theory(DisplayName = "a forbidden, an absent, an invalid or an empty outcome files no row, and answers as before")]
    [InlineData("forbidden")]
    [InlineData("notfound")]
    [InlineData("invalid")]
    [InlineData("empty")]
    public void A_refused_or_failed_outcome_files_no_row(string mode)
    {
        var session = Start();
        session.Mode(mode);

        var answer = session.Call("w.create");

        Assert.True(answer.IsError);
        Assert.Empty(session.Rows);
        Assert.Equal(1, session.Ran);
    }

    [Fact(DisplayName = "a caller the access question refuses never reaches the action and files no row")]
    public void A_refused_caller_files_no_row()
    {
        var session = Start();
        session.Deny("org:" + WriteAuditHosts.Session.Org);

        var answer = session.Call("w.create");

        Assert.True(answer.IsError);
        Assert.Empty(session.Rows);
        Assert.Equal(0, session.Ran);
    }

    [Fact(DisplayName = "a tool that names no Audit files no row")]
    public void A_tool_without_audit_files_no_row()
    {
        var session = Start();

        var answer = session.Call("w.read");

        Assert.Equal("done", answer.Text);
        Assert.Empty(session.Rows);
    }

    [Fact(DisplayName = "an exception of the audit method is not swallowed: it leaves the call, after the write ran")]
    public void An_exception_of_the_audit_method_propagates()
    {
        var session = Start();
        session.Throw();

        var thrown = Assert.Throws<InvalidOperationException>(() => session.Call("w.create"));

        Assert.Equal("audit store is down", thrown.Message);
        Assert.Equal(1, session.Ran);
        Assert.Empty(session.Rows);
    }
}
