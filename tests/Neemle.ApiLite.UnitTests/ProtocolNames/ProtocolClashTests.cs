using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolClashTests
{
    private static string Taken(string what, string protocol, string name, params string[] owners) => Refused(
        what, protocol, "the name '" + name + "' is given to " + string.Join(" and to ", owners)
            + "; give one another name on its marker, or rename the type");

    private static string Declared(
        string what, string protocol, string name, params string[] owners) => Refused(
        what, protocol, "the name '" + name + "' is given to " + string.Join(" and to ", owners)
            + "; no marker names a type, so rename one, or declare a type of its own where one is a closing of a "
            + "generic type");

    private static string Get(string marker, string name = "Read", string returns = "string", string route = "a") =>
        marker + " [Get(\"" + route + "\")] public Task<Outcome<" + returns + ">> " + name + "() => null!;\n";

    [Fact(DisplayName = "[APIL-273 AC3, AC6] two methods of one operation name in a service are refused by each "
        + "protocol, naming both")]
    public void Two_operations_of_one_name_are_refused()
    {
        var errors = Errors(Controller("OrdersController", """
            [Grpc] [Soap] [Get("{id}")] public Task<Outcome<string>> Read(Guid id) => null!;
            [Grpc] [Soap] [Get("")] public Task<Outcome<string>> Read(int page) => null!;
            """));

        const string Reason = "the methods Shop.OrdersController.Read(System.Guid) and "
            + "Shop.OrdersController.Read(int) both give the operation 'Read' of the service 'Orders'; rename one, or "
            + "name it on ";
        Assert.Equal(
            [
                Refused("Shop.OrdersController.Read", "SOAP", Reason + "[Soap]"),
                Refused("Shop.OrdersController.Read", "gRPC", Reason + "[Grpc]"),
            ],
            errors);
    }

    [Fact(DisplayName = "[APIL-273 AC2, AC3] two names given alike on two methods are refused too")]
    public void Two_given_names_are_refused()
    {
        var errors = Errors(Controller(
            "OrdersController", Get("[Grpc(\"Same\")]") + Get("[Grpc(\"Same\")]", "Find", route: "b")));

        Assert.Equal(
            [Refused("Shop.OrdersController.Find", "gRPC",
                "the methods Shop.OrdersController.Find() and Shop.OrdersController.Read() both give the operation "
                + "'Same' of the service 'Orders'; rename one, or name it on [Grpc]")],
            errors);
    }

    [Fact(DisplayName = "[APIL-273 AC3] two classes of one service name in an assembly are refused by each protocol")]
    public void Two_services_of_one_name_are_refused()
    {
        var errors = Errors(
            "namespace A { " + Controller("OrdersController", Get("[Grpc] [Soap]")) + " }\n"
            + "namespace B { " + Controller("OrdersController", Get("[Grpc] [Soap]", route: "b")) + " }");

        const string Reason = "the classes Shop.A.OrdersController and Shop.B.OrdersController both give a service "
            + "named 'Orders'; rename one, or name it on ";
        Assert.Equal(
            [
                Refused("Shop.A.OrdersController", "SOAP", Reason + "[SoapService]"),
                Refused("Shop.A.OrdersController", "gRPC", Reason + "[GrpcService]"),
            ],
            errors);
    }

    [Fact(DisplayName = "[APIL-273 AC3] two methods that give one gRPC message name in a package are refused; SOAP "
        + "keeps them apart by service")]
    public void Two_methods_of_one_message_name_are_refused()
    {
        var errors = Errors(
            Controller("UserGroupController", Get("[Grpc] [Soap]", "Get"))
            + Controller("UserController", Get("[Grpc] [Soap]", "GroupGet")));

        Assert.Equal(
            [
                Taken("Shop.UserGroupController.Get", "gRPC", "UserGroupGetRequest",
                    "the request of the operation Get of the service UserGroup",
                    "the request of the operation GroupGet of the service User"),
                Taken("Shop.UserGroupController.Get", "gRPC", "UserGroupGetResponse",
                    "the response of the operation Get of the service UserGroup",
                    "the response of the operation GroupGet of the service User"),
            ],
            errors);
    }

    [Fact(DisplayName = "[APIL-273 AC3] SOAP refuses an operation whose element is another's response element")]
    public void Two_operations_of_one_element_name_are_refused()
    {
        var actions = Get("[Soap]", "Get") + Get("[Soap]", "GetResponse", route: "b");

        Assert.Equal(
            [Taken("Shop.OrdersController.GetResponse", "SOAP", "GetResponse",
                "the request of the operation GetResponse of the service Orders",
                "the response of the operation Get of the service Orders")],
            Errors(Controller("OrdersController", actions)));
        Assert.Empty(Errors(Controller("OrdersController", actions.Replace("[Soap]", "[Grpc]"))));
    }

    [Theory(DisplayName = "[APIL-273 AC3] a declared type named like a request of its package or service is refused")]
    [InlineData("[Grpc]", "gRPC", "OrdersReadRequest")]
    [InlineData("[Soap]", "SOAP", "Read")]
    public void A_type_named_like_a_request_is_refused(string marker, string protocol, string type)
    {
        var declarations = "public sealed record " + type + "(string Id);"
            + Controller("OrdersController", Get(marker, returns: "List<" + type + ">"));

        Assert.Equal(
            [Taken("Shop.OrdersController.Read", protocol, type,
                "the request of the operation Read of the service Orders", "the type Shop." + type)],
            Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC3, AC6] a declared type named <Name>Input beside a type that takes that name is "
        + "refused")]
    public void A_type_named_like_an_input_is_refused()
    {
        var errors = Errors("""
            public sealed class Account
            {
                public string Name { get; set; } = "";
                public string Shown => Name;
            }
            public sealed record AccountInput(string Id);
            """ + Controller("OrdersController", """
            [Grpc] [Post("")]
            public Task<Outcome<List<Account>>> Add(List<Account> accounts) => null!;
            [Grpc] [Get("")] public Task<Outcome<List<AccountInput>>> Read() => null!;
            """));

        Assert.Equal(
            [Declared("Shop.OrdersController.Add", "gRPC", "AccountInput",
                "the request side of the type Shop.Account", "the type Shop.AccountInput")],
            errors);
    }

    [Fact(DisplayName = "[APIL-273 AC3] a declared type named like a gRPC service is refused; a WSDL keeps the two "
        + "apart")]
    public void A_type_named_like_a_service_is_refused()
    {
        var declarations = "public sealed record Settings(string Id);"
            + Controller("SettingsController", Get("[Grpc] [Soap]", returns: "List<Settings>"));

        Assert.Equal(
            [Taken("Shop.SettingsController.Read", "gRPC", "Settings",
                "the service Settings", "the type Shop.Settings")],
            Errors(declarations));
    }

    [Theory(DisplayName = "[APIL-273 AC3] two types of one name are refused, two closings of one generic type "
        + "included, with no number added")]
    [InlineData("A.Row", "B.Row", "Row", "Shop.A.Row", "Shop.B.Row")]
    [InlineData("Page<int>", "Page<string>", "Page", "Shop.Page<int>", "Shop.Page<string>")]
    public void Two_types_of_one_name_are_refused(
        string first, string second, string name, string one, string other)
    {
        var declarations = """
            namespace A { public sealed record Row(string Id); }
            namespace B { public sealed record Row(int Id); }
            public sealed record Page<T>(T Item);
            """
            + Controller("OrdersController", Get("[Grpc]", returns: "List<" + first + ">")
                + Get("[Grpc]", "Find", "List<" + second + ">", "b"));

        Assert.Equal(
            [Declared("Shop.OrdersController.Read", "gRPC", name, "the type " + one, "the type " + other)],
            Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC3] two enums of one name are refused once for the enum, not again for each "
        + "value")]
    public void Two_enums_of_one_name_are_refused_once()
    {
        var declarations = """
            namespace A { public enum Kind { One } }
            namespace B { public enum Kind { One } }
            public sealed record Row(A.Kind First, B.Kind Second);
            """
            + Controller("OrdersController", Get("[Grpc]", returns: "Row"));

        Assert.Equal(
            [Declared("Shop.OrdersController.Read", "gRPC", "Kind",
                "the enum Shop.A.Kind", "the enum Shop.B.Kind")],
            Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC3] fields of one protobuf JSON name are refused once in a message, and fields of "
        + "two messages are apart; SOAP keeps both")]
    public void Two_fields_of_one_json_name_are_refused()
    {
        var declarations = """
            public sealed record Row(
                [property: JsonPropertyName("order_id")] string Legacy,
                [property: JsonPropertyName("orderId")] string Current);
            public sealed record Filter([property: JsonPropertyName("page_size")] int Size);
            public sealed record Page([property: JsonPropertyName("pageSize")] int Size);
            """
            + Controller("OrdersController", """
                [Grpc] [Soap] [Post("")]
                public Task<Outcome<Page>> Add(Filter filter) => null!;
                [Grpc] [Soap] [Get("")] public Task<Outcome<List<Row>>> Read() => null!;
                """);

        Assert.Equal(
            [Refused("Shop.OrdersController.Read", "gRPC",
                "the fields 'orderId' and 'order_id' of one message have one protobuf JSON name, 'orderId'; rename "
                + "one")],
            Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC3] enum values of one protobuf value name are refused unless they are one "
        + "number; SOAP keeps them")]
    public void Two_values_of_one_protobuf_name_are_refused()
    {
        var declarations = """
            public enum Rate { None = 0, Mbps = 1, MBps = 2 }
            public enum Alias { None = 0, On = 1, ON = 1 }
            public sealed record Row(Rate Rate, Alias Alias);
            """
            + Controller("OrdersController", Get("[Grpc] [Soap]", returns: "Row"));

        Assert.Equal(
            [Refused("Shop.OrdersController.Read", "gRPC",
                "the values 'Mbps' and 'MBps' of the enum Rate are one value name to protobuf, 'Mbps'; rename one")],
            Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC3] two enum values that give one name are refused")]
    public void Two_values_of_one_name_are_refused()
    {
        var declarations = """
            public enum A { B_C }
            public enum A_B { C }
            public sealed record Row(A First, A_B Second);
            """
            + Controller("OrdersController", Get("[Grpc]", returns: "Row"));

        Assert.Equal(
            [Declared("Shop.OrdersController.Read", "gRPC", "A_B_C",
                "the value B_C of the enum A", "the value C of the enum A_B")],
            Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC3] types of one name in two gRPC packages or two SOAP services do not collide")]
    public void Another_package_or_service_holds_its_own_names()
    {
        var declarations = """
            namespace A { public sealed record Row(string Id); }
            namespace B { public sealed record Row(int Id); }
            """
            + Controller("OrdersController", Get("[Grpc] [Soap]", returns: "List<A.Row>"))
            + Controller("ItemsController", Get("[Grpc] [Soap]", returns: "List<B.Row>", route: "b"),
                "[GrpcService(\"shop.items\")]");

        Assert.Empty(Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC1] one type used by two actions of a scope is one name")]
    public void One_type_used_twice_is_one_name() => Assert.Empty(Errors(
        "public sealed record Row(string Id);"
        + Controller("OrdersController", Get("[Grpc] [Soap]", returns: "List<Row>")
            + Get("[Grpc] [Soap]", "Find", "List<Row>", "b"))));
}
