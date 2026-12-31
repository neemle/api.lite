using System.Globalization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolOptionsTests
{
    private const long ServerDefault = 30_000_000;

    [Fact(DisplayName = "[APIL-235 AC2] the gRPC and SOAP defaults are those of the SPEC-023 E table")]
    public void The_defaults_are_those_of_the_table()
    {
        var options = new ApiLiteOptions();

        Assert.True(options.Grpc.Enabled);
        Assert.Equal("", options.Grpc.Path);
        Assert.Null(options.Grpc.MaxMessageBytes);
        Assert.Equal(64, options.Grpc.MaxDepth);
        Assert.True(options.Soap.Enabled);
        Assert.Equal("/soap", options.Soap.Path);
        Assert.Null(options.Soap.MaxMessageBytes);
        Assert.Equal(64, options.Soap.MaxDepth);
    }

    [Fact(DisplayName = "[APIL-235 AC2] what a host sets is what the options hold, each protocol its own")]
    public void A_host_sets_each_protocol_on_its_own()
    {
        var options = new ApiLiteOptions();

        options.Grpc.Enabled = false;
        options.Grpc.Path = "/rpc";
        options.Grpc.MaxMessageBytes = 1;
        options.Grpc.MaxDepth = 1;

        Assert.False(options.Grpc.Enabled);
        Assert.Equal("/rpc", options.Grpc.Path);
        Assert.Equal(1, options.Grpc.MaxMessageBytes);
        Assert.Equal(1, options.Grpc.MaxDepth);
        Assert.True(options.Soap.Enabled);
        Assert.Equal("/soap", options.Soap.Path);
        Assert.Null(options.Soap.MaxMessageBytes);
        Assert.Equal(64, options.Soap.MaxDepth);
    }

    [Theory(DisplayName = "[APIL-235 AC2] a limit that is not over zero is refused and the option keeps its value")]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_limit_that_is_not_over_zero_is_refused(int value)
    {
        var options = new GrpcOptions { MaxMessageBytes = 10 };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxMessageBytes = value);
        Assert.Throws<ArgumentOutOfRangeException>(() => options.MaxDepth = value);
        Assert.Equal(10, options.MaxMessageBytes);
        Assert.Equal(64, options.MaxDepth);
    }

    [Fact(DisplayName = "[APIL-235 AC2] without a statement of the server the limit is REST's own default")]
    public void A_server_that_states_no_limit_gives_rests_default()
    {
        var limit = new SoapOptions().MessageLimit(new DefaultHttpContext());

        Assert.Equal(ServerDefault, limit);
        Assert.Equal(new KestrelServerOptions().Limits.MaxRequestBodySize, limit);
    }

    [Theory(DisplayName = "[APIL-235 AC2] an unset message limit follows the server's request body limit")]
    [InlineData(0L, 0L)]
    [InlineData(1234L, 1234L)]
    [InlineData(64_000_000L, 64_000_000L)]
    [InlineData(long.MaxValue, long.MaxValue)]
    [InlineData(null, ServerDefault)]
    public void An_unset_limit_follows_the_server(long? stated, long expected)
    {
        var context = Stating(stated);

        Assert.Equal(expected, new GrpcOptions().MessageLimit(context));
        Assert.Equal(expected, new SoapOptions().MessageLimit(context));
    }

    [Fact(DisplayName = "[APIL-235 AC2] a set message limit is the limit, and unsetting it follows the server again")]
    public void A_set_limit_is_the_limit()
    {
        var options = new GrpcOptions { MaxMessageBytes = 5000 };
        var context = Stating(1234);

        Assert.Equal(5000, options.MessageLimit(context));
        options.MaxMessageBytes = null;
        Assert.Equal(1234, options.MessageLimit(context));
    }

    [Fact(DisplayName = "[APIL-235 AC2] the limit is read from the request of a Kestrel server")]
    public async Task The_limit_is_the_one_kestrel_states()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 4321);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app = builder.Build();
        var options = new ApiLiteOptions();
        app.Run(context => context.Response.WriteAsync(
            options.Grpc.MessageLimit(context).ToString(CultureInfo.InvariantCulture)));
        await app.StartAsync();
        using var client = new HttpClient();

        Assert.Equal("4321", await client.GetStringAsync(new Uri(app.Urls.First())));
    }

    private static DefaultHttpContext Stating(long? bytes)
    {
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpMaxRequestBodySizeFeature>(new Statement { MaxRequestBodySize = bytes });
        return context;
    }

    private sealed class Statement : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;

        public long? MaxRequestBodySize { get; set; }
    }
}
