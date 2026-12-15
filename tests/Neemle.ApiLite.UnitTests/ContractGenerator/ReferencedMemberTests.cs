using Xunit;
using static Neemle.ApiLite.Tests.AccessRows;
using static Neemle.ApiLite.Tests.ServedLibraryTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ReferencedMemberTests
{
    private const string Reference = "; fix that assembly or remove the reference";

    private const string CallerRead = "it is read only on a parameter of an action or [McpTool] method; anywhere else "
        + "the parameter gets what its caller passes, for a request body the client's value";

    private const string Declaration = """
        [assembly: ApiLiteGate(typeof(LibGateAttribute), Model = "tenantId", Method = "TenantOwner")]

        public class LibGateAttribute : Attribute { }

        """;

    private const string Served = "[Authorize] [Post(\"x\")] public Task Run(Body body) => Task.CompletedTask; }";

    private const string Binds = "[ApiController(\"a\")] public class A { " + Served;

    private const string Tool = "[McpTool(\"l.run\")] public Task Run() => Task.CompletedTask; }";

    [Theory(DisplayName = "[SEC][APIL-199] N1 APILITE063 reads the constructor parameters of a served type of a "
        + "reference")]
    [InlineData("public class Tools { public Tools([CurrentUser] Guid who) { } " + Tool, "Tools.Tools(System.Guid)",
        "CurrentUser", CallerRead + Reference)]
    [InlineData("public class Tools { public Tools([LibGate] string who) { } " + Tool, "Tools.Tools(string)",
        "LibGate", SweptAccessTests.Signature + Reference)]
    [InlineData("public record Tools([CurrentPat] McpCaller Who) { " + Tool, "Tools.Tools(Neemle.ApiLite.McpCaller)",
        "CurrentPat", CallerRead + Reference)]
    public void A_constructor_parameter_of_a_served_tool_class_is_read(
        string types, string carrier, string gate, string why)
    {
        var library = Named("Lib", Declaration + types);

        Assert.Equal([Gate(carrier + " (assembly Lib)", gate, why)],
            Messages(Plain(HostsTools, library), "APILITE063"));
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 APILITE063 reads the constructor parameters of a served controller of a "
        + "reference")]
    public void A_constructor_parameter_of_a_served_controller_is_read()
    {
        var library = Image(Library("[ApiController(\"a\")] public class Api { public Api([CurrentUser] Guid who) { } "
            + "[Authorize] [Get(\"x\")] public Task Run() => Task.CompletedTask; }"));

        Assert.Equal([Gate("Api.Api(System.Guid) (assembly Lib)", "CurrentUser", CallerRead + Reference)],
            Messages(Plain("", library), "APILITE063"));
    }

    [Fact(DisplayName = "[SEC][APIL-199] N1 a served type of a reference with plain constructor parameters is quiet")]
    public void A_plain_constructor_is_not_reported()
    {
        var library = Named("Lib", "public class Tools { public Tools(string name) { } " + Tool);

        Assert.Empty(Messages(Plain(HostsTools, library), "APILITE063"));
    }

    [Theory(DisplayName = "[SEC][APIL-199] N1 APILITE063 reads the constructors and accessors of a body type of a "
        + "reference that a served call binds")]
    [InlineData("public sealed class Body { [LibGate] public Body() { } public string? Name { get; set; } }",
        "Body.Body()")]
    [InlineData("public sealed class Body { public string? Name { [LibGate] get; set; } }", "Body.Name.get")]
    [InlineData("public sealed class Body { public string? Name { get; [LibGate] set; } }", "Body.Name.set")]
    [InlineData("public sealed class Body { public string? Name { get; [return: LibGate] set; } }", "Body.Name.set")]
    public void A_member_of_a_bound_body_of_a_reference_is_read(string body, string carrier)
    {
        var library = Named("Lib", Declaration + body);

        var message = Assert.Single(Messages(Plain(Binds + "\n", library), "APILITE063"));

        Assert.StartsWith(Gate(carrier + " (assembly Lib)", "LibGate", ""), message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][APIL-199] F1 APILITE063 ends a gate on a constructor parameter of a reference with "
        + "the library remedy")]
    [InlineData("public record Tools([LibGate] string Who) { " + Tool, HostsTools, "Tools.Tools(string)")]
    [InlineData("public sealed class Body { public Body([LibGate] string name) { } public string? Name { get; set; } }",
        Binds + "\n", "Body.Body(string)")]
    public void A_gate_on_a_referenced_constructor_parameter_names_the_library(
        string types, string host, string carrier)
    {
        var library = Named("Lib", Declaration + types);

        Assert.Equal([Gate(carrier + " (assembly Lib)", "LibGate", SweptAccessTests.Signature + Reference)],
            Messages(Plain(host, library), "APILITE063"));
    }

    [Fact(DisplayName = "[SEC][APIL-199] F1 APILITE063 ends a [RequirePermission] on a getter of a referenced body "
        + "with the library remedy")]
    public void A_permission_on_a_referenced_getter_names_the_library()
    {
        var library = Named("Lib", "public sealed class Body { public string? Name { [RequirePermission(\"p\")] get; "
            + "set; } }");

        Assert.Equal(
            [Gate("Body.Name.get (assembly Lib)", "RequirePermission", SweptAccessTests.NotServed + Reference)],
            Messages(Plain(Binds + "\n", library), "APILITE063"));
    }

    [Theory(DisplayName = "[SEC][APIL-199] F2 APILITE063 ends a shadowed [CurrentPat] of a reference with the library "
        + "remedy, once for the parameter")]
    [InlineData("public class Tools { [McpTool(\"l.run\")] public Task Run([CurrentUser] [CurrentPat] Guid who) => "
        + "Task.CompletedTask; }", "Tools.Run")]
    [InlineData("public class Tools { public Tools([CurrentUser] [CurrentPat] Guid who) { } " + Tool,
        "Tools.Tools(System.Guid)")]
    public void A_shadowed_pat_in_a_reference_names_the_library_once(string types, string carrier)
    {
        var library = Named("Lib", types);

        Assert.Equal(
            [Gate(carrier + " (assembly Lib)", "CurrentPat", "it is never read: [CurrentUser] on the same parameter "
                + "takes precedence; remove one of them" + Reference)],
            Messages(Plain(HostsTools, library), "APILITE063"));
    }
}
