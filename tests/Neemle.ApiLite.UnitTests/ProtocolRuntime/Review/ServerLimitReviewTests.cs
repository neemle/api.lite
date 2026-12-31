// Provenance: APIL-235, FULL, round 1. The source below this line is the reviewer's, unchanged.
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ServerLimitReviewTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unset_message_limit_preserves_the_servers_stated_limit(
        bool grpc)
    {
        const long serverLimit = 3L * 1024 * 1024 * 1024;

        var context = new DefaultHttpContext();
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(
            new ServerLimit { MaxRequestBodySize = serverLimit });

        ProtocolOptions options = grpc
            ? new GrpcOptions()
            : new SoapOptions();

        Assert.Equal(serverLimit, (long)options.MessageLimit(context));
    }

    private sealed class ServerLimit : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;

        public long? MaxRequestBodySize { get; set; }
    }
}
