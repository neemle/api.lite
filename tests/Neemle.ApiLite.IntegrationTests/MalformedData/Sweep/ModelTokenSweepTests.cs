using System.Collections;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection(nameof(SweepHost))]
public sealed class ModelTokenSweepTests(SweepHost sweep)
{
    private const string Id = "11111111-1111-1111-1111-111111111111";

    private async Task Refused(string source, string access, string path, string token, string kind)
    {
        var site = await sweep.Models(source);
        var request = new HttpRequestMessage(HttpMethod.Get, "/" + path);
        request.Headers.Add(SecHeaderAuthenticator.Header, SweepHost.User);

        var answer = await site.Send(request);

        Assert.Equal(
            (400, ValidationResponse.ErrorBody($"route parameter '{token}' must be a valid {kind}"), false),
            (answer.Status, answer.Text, answer.Ran));
        var host = site.Services.GetService(site.Assembly.GetType(access)!)!;
        Assert.Empty((ICollection)host.GetType().GetProperty("Calls")!.GetValue(host)!);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a malformed Guid model token, the audit read included, answers 400 "
                          + "and the host is asked nothing")]
    [InlineData("s/junk", "scopeId")]
    [InlineData("s/6850137070907324253", "scopeId")]
    [InlineData("a/junk/" + Id, "scopeId")]
    [InlineData("a/" + Id + "/junk", "id")]
    public Task A_malformed_guid_token_is_refused(string path, string token) =>
        Refused(SweepModels.Scoped, "LvAccess", path, token, "guid");

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a malformed number model token answers 400 and the host is asked "
                          + "nothing")]
    [InlineData("p/seven", "projectId", "int")]
    [InlineData("p/3000000000", "projectId", "int")]
    [InlineData("j/seven", "jobId", "long")]
    [InlineData("j/9223372036854775808", "jobId", "long")]
    public Task A_malformed_number_token_is_refused(string path, string token, string kind) =>
        Refused(SweepModels.Numbered, "OrgAccess", path, token, kind);
}
