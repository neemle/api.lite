// APIL-60 FULL round 1, exchange P4, finding D2: the plant is the reviewer's text; the regex under test is the one
// McpAdmissionStageEmissionTests reads the stage line with (not a copy of it).
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AdmissionStageRegexGuardTests
{
    private const string Args =
        "__sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.TenantFree, null, null, null, null";

    [Fact(DisplayName = "the stage line is not found when it returns another admission than the one it bound")]
    public void The_stage_line_regex_refuses_the_wrong_admission_result()
    {
        var mutated = "if (await AdmitTenancy(" + Args + ") is { } __admission0) { return __admission1; }";

        Assert.Empty(McpAdmissionStageEmissionTests.StageLine.Matches(mutated));
    }

    [Theory(DisplayName = "the stage line is found, with its arguments, when it returns the admission it bound")]
    [InlineData("__admission0", "__admission0")]
    [InlineData("__admission12", "__admission12")]
    public void The_stage_line_regex_reads_the_matching_admission_result(string bound, string returned)
    {
        var generated =
            "if (await AdmitTenancy(" + Args + ") is { } " + bound + ")\n{\n    return " + returned + ";\n}";

        var matches = McpAdmissionStageEmissionTests.StageLine.Matches(generated);

        Assert.Single(matches);
        Assert.Equal(Args, matches[0].Groups["args"].Value);
    }

    [Theory(DisplayName = "the stage line is not found when the number of the returned admission is another one")]
    [InlineData("__admission0", "__admission10")]
    [InlineData("__admission10", "__admission1")]
    public void The_stage_line_regex_refuses_a_number_that_is_only_a_prefix(string bound, string returned)
    {
        var generated = "if (await AdmitTenancy(" + Args + ") is { } " + bound + ") { return " + returned + "; }";

        Assert.Empty(McpAdmissionStageEmissionTests.StageLine.Matches(generated));
    }

    [Fact(DisplayName = "the stage line is found when a string among its arguments holds a semicolon, and its arguments are read whole")]
    public void The_stage_line_regex_reads_a_string_argument_that_holds_a_semicolon()
    {
        const string args = "__sp, __id, __uid, global::Neemle.ApiLite.McpTenancyClass.Resolved, null, null, \"a;b\", null";
        var generated = "if (await AdmitTenancy(" + args + ") is { } __admission3)\n{\n    return __admission3;\n}";

        var matches = McpAdmissionStageEmissionTests.StageLine.Matches(generated);

        Assert.Single(matches);
        Assert.Equal(args, matches[0].Groups["args"].Value);
    }
}
