using Microsoft.CodeAnalysis;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class NonGuidConfiguredTokenAttackTests
{
    [Fact(Skip = "HELD (APIL-180, FULL, round 2): the hook reads the declared id type in APIL-181 AC7; "
                 + "routing record: the APIL-180 TL review of 7438813")]
    public void String_model_id_must_not_get_a_guid_only_hook()
    {
        const string declarations = """
            [assembly: ApiLiteModel("tenantId", typeof(string), typeof(GateAccess))]
            """;

        const string member = """
            [Authorize]
            [Get("x/{tenantId}")]
            public Task<IResult> A(string tenantId) => null!;
            """;

        var run = GateHost.Run(member, declarations: declarations);
        var endpoints = run.Text("ApiLite.Endpoints.g.cs");

        Assert.True(
            run.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error)
            || !endpoints.Contains(
                "global::System.Guid.Parse(ctx.Request.RouteValues[\"tenantId\"]",
                StringComparison.Ordinal),
            "A declared string ID must be supported or rejected at build time; "
            + "a Guid-only hook throws for a valid string ID such as 'acme'.");
    }
}
