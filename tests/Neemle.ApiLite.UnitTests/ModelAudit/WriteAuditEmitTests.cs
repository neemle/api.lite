using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.GeneratedText;

namespace Neemle.ApiLite.Tests;

// APIL-190 AC1: what the wrapper of a write tool of a declaring host says, in order: the call of the declared method
// is bound by the name of each of its parameters, awaited, and placed after the outcome and unwrap guards and before
// the answer; no host Stamp, no host Audit, no stamp member is read.
[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class WriteAuditEmitTests
{
    private const string Call = "await global::Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions"
        + ".GetRequiredService<global::WaAudit>(__sp).Record(\"{0}\", __v{1}.ProjectId, __v{1}.OrgId, __v{1}.Id, "
        + "\"item\", __uid);";

    private static string Wrapper(string tool) =>
        Compact(McpSecurityHarness.Wrapper(WriteAuditHosts.Shared.Value.Tools, McpToolGenerator.MethodName(tool)));

    [Fact(DisplayName = "the call names the declared service from the request scope and binds each parameter by its "
        + "name, in the order the method declares them")]
    public void The_call_is_bound_by_name()
    {
        var body = Wrapper("w.create");

        Assert.Contains(Compact(string.Format(Call, "created", "")), body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the call lands after the outcome guard and the unwrap guard and before the answer")]
    public void The_call_is_placed_after_the_guards()
    {
        var body = Wrapper("w.create");

        var error = body.IndexOf("__outcome.Error is{}__e", StringComparison.Ordinal);
        var unwrap = body.IndexOf("__outcome.Value is not{}__v", StringComparison.Ordinal);
        var audit = body.IndexOf(Compact(string.Format(Call, "created", "")), StringComparison.Ordinal);
        var answer = body.IndexOf("return global::Neemle.ApiLite.McpWire.ToolText(", StringComparison.Ordinal);

        Assert.True(error >= 0 && unwrap > error, body);
        Assert.True(audit > unwrap, "the row is filed after the outcome is known to be a value:\n" + body);
        Assert.True(answer > audit, "the row is filed before the answer is written:\n" + body);
    }

    [Fact(DisplayName = "a path that steps into the OK value reads the row there")]
    public void A_path_reads_the_row_it_names()
    {
        var body = Wrapper("w.nested");

        Assert.Contains(Compact(string.Format(Call, "moved", ".Item")), body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "no stamp, no host audit and no stamp member is emitted on this path")]
    public void No_stamp_and_no_host_audit_is_emitted()
    {
        var body = Wrapper("w.create");

        Assert.DoesNotContain("Stamp(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("await Audit(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Ten" + "antId", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Sc" + "opeId", body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a tool that names no Audit emits no call of the declared method")]
    public void A_tool_without_audit_emits_none()
    {
        var body = Wrapper("w.read");

        Assert.DoesNotContain("WaAudit", body, StringComparison.Ordinal);
    }
}
