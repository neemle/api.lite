using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolMarkerNameTests
{
    private static string Orders(string service, string markers = "[Grpc] [Soap]") => Controller(
        "OrdersController", markers + " [Get(\"one\")] public Task<Outcome<string>> Read() => null!;", service);

    [Fact(DisplayName = "[APIL-273 AC2] the names of [GrpcService] and [Grpc] replace the defaults and carry into the "
        + "message names")]
    public void Grpc_markers_name_the_method()
    {
        var read = Operation(
            Compile(Orders("[GrpcService(\"shop.v1\", \"Billing\")]", "[Grpc(\"Fetch\")]")), ProtocolNames.Grpc);

        Assert.Equal(("shop.v1", "Billing", "Fetch"), (read.Owner.Namespace, read.Owner.Name, read.Name));
        Assert.Equal("BillingFetchRequest", read.Request);
        Assert.Equal("BillingFetchResponse", read.Response);
    }

    [Fact(DisplayName = "[APIL-273 AC2] the names of [SoapService] and [Soap] replace the defaults and carry into the "
        + "soapAction and the elements")]
    public void Soap_markers_name_the_operation()
    {
        var read = Operation(
            Compile(Orders("[SoapService(\"urn:acme:billing\", \"Bills\")]", "[Soap(\"Fetch\")]")),
            ProtocolNames.Soap);

        Assert.Equal(("urn:acme:billing", "Bills", "Fetch"), (read.Owner.Namespace, read.Owner.Name, read.Name));
        Assert.Equal("urn:acme:billing/Fetch", read.SoapAction);
        Assert.Equal("FetchResponse", read.Response);
    }

    [Theory(DisplayName = "[APIL-273 AC2] a marker that names one of the two leaves the other at its default")]
    [InlineData("[GrpcService(\"shop.v2\")]", ProtocolNames.Grpc, "shop.v2", "Orders")]
    [InlineData("[GrpcService(name: \"Bills\")]", ProtocolNames.Grpc, "shop.orders", "Bills")]
    [InlineData("[SoapService(name: \"Bills\")]", ProtocolNames.Soap, "urn:shop.orders:Bills", "Bills")]
    [InlineData("[SoapService(\"http://acme/o\")]", ProtocolNames.Soap, "http://acme/o", "Orders")]
    [InlineData("[GrpcService(\"\", \"\")]", ProtocolNames.Grpc, "shop.orders", "Orders")]
    public void One_name_alone_is_given(string attribute, string protocol, string space, string service)
    {
        var read = Operation(Compile(Orders(attribute)), protocol);

        Assert.Equal((space, service, "Read"), (read.Owner.Namespace, read.Owner.Name, read.Name));
    }

    [Fact(DisplayName = "[APIL-273 AC2] [GrpcService] renames no SOAP name")]
    public void A_grpc_rename_leaves_soap()
    {
        var read = Operation(Compile(Orders("[GrpcService(\"x.y\", \"Z\")]")), ProtocolNames.Soap);

        Assert.Equal("urn:shop.orders:Orders/Read", read.SoapAction);
    }

    [Fact(DisplayName = "[APIL-273 AC2] an attribute of the same short name in another namespace names nothing")]
    public void A_foreign_attribute_is_not_a_marker()
    {
        var declarations = Orders("[Other.GrpcService]")
            + "namespace Other { public sealed class GrpcServiceAttribute : System.Attribute; }";

        var read = Operation(Compile(declarations), ProtocolNames.Grpc);

        Assert.Equal("Orders", read.Owner.Name);
    }
}
