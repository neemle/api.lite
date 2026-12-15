using Xunit;
using static Neemle.ApiLite.Tests.RemedyRun;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ShadowedPatTests
{
    private static string Action(string parameter) =>
        "[ApiController(\"a\")] public class C { [Get(\"x\")] public Task<IResult> Get(" + parameter + ") => " + Ran
        + "; }\n";

    [Fact(DisplayName = "[SEC][APIL-199] R3 [CurrentPat] on a parameter that also carries [CurrentUser] is never read")]
    public void A_pat_beside_a_user_is_refused()
    {
        var refused = PlacementRun.Build("Host", Action("[CurrentUser] [CurrentPat] Guid who"));

        Refused(refused, "APILITE063: C.Get: the gate attribute [CurrentPat] is never asked: it is never read: "
            + "[CurrentUser] on the same parameter takes precedence; remove one of them");
        Clean(PlacementRun.Build("Host", Action("[CurrentUser] Guid who")));
    }
}
