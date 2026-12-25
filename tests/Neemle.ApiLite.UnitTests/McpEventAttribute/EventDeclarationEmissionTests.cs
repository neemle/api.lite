using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.EventDeclarationFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EventDeclarationEmissionTests
{
    private const string Plain = """{"type":"object","required":[],"properties":{}}""";

    private const string Payload = """{"type":"object","required":["id"],"properties":{"id":{"type":"string"}}}""";

    private const string Delivery = "(global::Neemle.ApiLite.McpEventDelivery)";

    private const string Security = "newglobal::Neemle.ApiLite.McpToolSecurity(global::Neemle.ApiLite.McpToolAccess.";

    [Fact(DisplayName = "[SEC][UC-045] [APIL-114 AC8] the golden of the emitted declarations, in name order: the "
                        + "permission, the signed-in caller and no access")]
    public void The_declarations()
    {
        var run = Run("""
            [McpEvent("b.permitted", Description = "two", Delivery = McpEventDelivery.Push)]
            [RequirePermission("events.read")]
            [Authorize]
            public sealed record B(string Id);

            [McpEvent("c.open")]
            public sealed record C(string Id);

            [McpEvent("a.signed")]
            [Authorize]
            public sealed record A(string Id);
            """);

        string[][] expected =
        [
            ["a.signed", "", Delivery + "(0)", Plain, Payload, Security + "Authenticated)"],
            ["b.permitted", "two", Delivery + "(2)", Plain, Payload, Security + "Permission(\"events.read\"))"],
            ["c.open", "", Delivery + "(0)", Plain, Payload, "null"],
        ];
        Assert.Equal(expected, Declared(run).ToArray());
    }

    private const string Tool = """
        public class Tools
        {
            [McpTool("t", Description = "d")]
            public Task Go() => Task.CompletedTask;
        }
        """;

    [Fact(DisplayName = "[UC-045] [APIL-114 AC7] a host with tools and event types is given both, one without event "
                        + "types no event member, and one with event types only no tool member")]
    public void What_each_host_is_given()
    {
        const string declared = """
            [McpEvent("a")]
            [Authorize]
            public sealed record A(string Id);
            """;

        var both = Run(Tool + declared).Text(RegistrationGenerator.McpHint);
        var tools = Run(Tool).Text(RegistrationGenerator.McpHint);
        var events = Run(declared).Text(RegistrationGenerator.McpHint);

        Assert.Contains("ApiLiteCatalogue", both, StringComparison.Ordinal);
        Assert.Contains("EventTypes", both, StringComparison.Ordinal);
        Assert.Contains("ApiLiteCatalogue", tools, StringComparison.Ordinal);
        Assert.DoesNotContain("EventTypes", tools, StringComparison.Ordinal);
        Assert.Contains("RegisterMcpHost", events, StringComparison.Ordinal);
        Assert.Contains("EventTypes", events, StringComparison.Ordinal);
        Assert.DoesNotContain("ApiLiteCatalogue", events, StringComparison.Ordinal);
        Assert.DoesNotContain("Dispatch", events, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-045] [APIL-114 AC1] an event type in a referenced assembly is declared by the host")]
    public void A_referenced_type_is_declared()
    {
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            [Path.Combine(AppContext.BaseDirectory, "Neemle.ApiLite.Runtime.dll")]);
        var library = GeneratorCompileHarness.Compile(
            "EventLibrary",
            "namespace Lib { public static class Outer { [Neemle.ApiLite.McpEvent(\"lib.done\")] "
            + "public sealed record Done(string Id); } }",
            references);

        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "EventApp", Head, [.. references, GeneratorCompileHarness.ImageReference(library)]),
            new RegistrationGenerator());

        Assert.Equal("lib.done", Assert.Single(Declared(run))[0]);
    }

    private const string Stubs = """
        namespace Neemle.ApiLite
        {
            public class McpHost { }
            public sealed class McpToolHostAttribute : System.Attribute { }
            public sealed class McpToolAttribute : System.Attribute { }
            public sealed class McpEventAttribute : System.Attribute { public McpEventAttribute(string name) { } }
            public sealed class RequirePermissionAttribute : System.Attribute
            {
                public RequirePermissionAttribute(string permission) { }
            }
            public sealed class AuthorizeAttribute : System.Attribute
            {
                public AuthorizeAttribute() { }
                public AuthorizeAttribute(string policy) { }
                public string Roles { get; set; } = "";
            }
        }

        [Neemle.ApiLite.McpToolHost] public partial class Host : Neemle.ApiLite.McpHost;
        [Neemle.ApiLite.McpEvent("a"), Neemle.ApiLite.Authorize("policy")] public sealed record A(string Id);
        [Neemle.ApiLite.McpEvent("b"), Neemle.ApiLite.Authorize(Roles = "role")] public sealed record B(string Id);
        [Neemle.ApiLite.McpEvent("c"), Neemle.ApiLite.Authorize] public sealed record C(string Id);
        [Neemle.ApiLite.McpEvent("d"), Neemle.ApiLite.Authorize("policy"), Neemle.ApiLite.RequirePermission("p")]
        public sealed record D(string Id);
        [Neemle.ApiLite.McpEvent("e"), Neemle.ApiLite.RequirePermission("p")] public sealed record E(string Id);
        """;

    [Fact(DisplayName = "[SEC][UC-045] [APIL-114 AC3] an [Authorize] that carries an argument is no access")]
    public void An_argument_the_reader_does_not_know_is_no_access()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile("EventStubs", Stubs, GeneratorCompileHarness.FrameworkReferences()),
            new RegistrationGenerator());

        string[] expected = ["null", "null", Security + "Authenticated)", "null", Security + "Permission(\"p\"))"];
        Assert.Equal(expected, Declared(run).Select(x => x[5]).ToArray());
    }
}
