using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Neemle.ApiLite;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequiredBodyFirstModeWorkTests
{
    private const string Shape =
        """
        [
            {
                "FirstName": [3, -1],
                "LastName": [3, -1],
                "Email": [3, -1]
            }
        ]
        """;

    private sealed class CountingNamingPolicy
        : JsonNamingPolicy
    {
        public int Calls { get; private set; }

        public override string ConvertName(string name)
        {
            Calls++;
            return JsonNamingPolicy.CamelCase.ConvertName(name);
        }
    }

    [Fact]
    public async Task First_mode_stops_after_first_missing_member()
    {
        var policy = new CountingNamingPolicy();

        var context = new DefaultHttpContext();

        context.Request.ContentType = "application/json";

        using var stream = new MemoryStream(
            Encoding.UTF8.GetBytes("{}"));

        context.Request.Body = stream;

        var response = await RequiredBody.FindAsync(
            context.Request,
            Shape,
            ignoreCase: false,
            naming: policy);

        Assert.Equal(
            ValidationResponse.ErrorBody(
                "firstName is required"),
            response);

        Assert.Equal(1, policy.Calls);
    }
}
