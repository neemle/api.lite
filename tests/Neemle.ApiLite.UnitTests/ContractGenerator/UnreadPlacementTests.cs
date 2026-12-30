using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AccessRows;
using static Neemle.ApiLite.Tests.ServedLibraryTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UnreadPlacementTests
{
    private const string CallerValue = "it is read only on a parameter of an action or [McpTool] method; anywhere "
        + "else the parameter gets what its caller passes, for a request body the client's value; move it there or "
        + "remove it";

    private const string ToolOnly = "only an [McpTool]'s [McpAccess] is read; put it on an [McpTool] method, or "
        + "remove it";

    private const string NoOwnAccess = "the served method carries no [McpAccess] of its own; put one on it, or "
        + "remove this one";

    private const string Declaration = """
        [assembly: ApiLiteGate(typeof(LibGateAttribute), Model = "tenantId", Method = "TenantOwner")]

        public class LibGateAttribute : Attribute { }

        """;

    private const string Bound = "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] ";

    private const string Api = "[ApiController(\"a\")] public record Api { [Authorize] [Get(\"{tenantId}/x\")] ";

    [Theory(DisplayName = "[APIL-199] a record controller of a reference is not emitted, so neither APILITE063 nor "
        + "APILITE064 reports it")]
    [InlineData(Api + "[LibGate] public " + ById + " }")]
    [InlineData("[ApiController(\"a\")] public record class Api { [Authorize] [Get(\"{tenantId}/x\")] [LibGate] "
        + "public " + ById + " }")]
    public void A_record_controller_of_a_reference_is_not_served(string api)
    {
        var library = Named("Lib", Declaration + api);
        const string model = """
            [assembly: ApiLiteModel("tenantId", typeof(Guid), typeof(object))]

            """;

        var compilation = Plain(model, library);

        Assert.Empty(Messages(compilation, "APILITE063"));
        Assert.Empty(Messages(compilation, "APILITE064"));
    }

    [Fact(DisplayName = "[APIL-199] an attribute of a reference that only shares the name of a declared gate is not "
        + "reported")]
    public void A_same_named_attribute_of_a_reference_is_not_a_gate()
    {
        var library = Named(
            "Lib", "internal sealed class LibGateAttribute : Attribute { } public class Tools { [Authorize] " + Tool
            + "[LibGate] public " + Ret + " }");
        const string host = """
            [assembly: ApiLiteGate(typeof(LibGateAttribute), Model = "tenantId", Method = "TenantOwner")]

            public class LibGateAttribute : Attribute { }

            [McpToolHost] public partial class Host : McpHost;
            """;

        Assert.Empty(Messages(Plain(host, library), "APILITE063"));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses [CurrentUser] and [CurrentPat] on a parameter that "
        + "no served method binds")]
    [InlineData("public sealed record Body([CurrentUser] string UserId);", "Body.Body(string)", "CurrentUser")]
    [InlineData("public class Body { public Body([CurrentUser] string userId) { } }", "Body.Body(string)",
        "CurrentUser")]
    [InlineData("public class Body { public string UserId { get; [param: CurrentUser] set; } = \"\"; }",
        "Body.UserId.set", "CurrentUser")]
    [InlineData("public class Help { public Task Run([CurrentUser] string userId) => Task.CompletedTask; }",
        "Help.Run", "CurrentUser")]
    [InlineData("public sealed record Body([CurrentPat] McpCaller Caller);", "Body.Body(Neemle.ApiLite.McpCaller)",
        "CurrentPat")]
    public void A_current_value_outside_a_served_method_is_refused(string classes, string carrier, string name)
    {
        var source = Source(classes);

        var diagnostic = Assert.Single(Reported(Compile(source)));

        Assert.Equal(Gate(carrier, name, CallerValue), Message(diagnostic));
        Assert.Equal(name, Marked(source, diagnostic));
    }

    [Fact(DisplayName = "[APIL-199] [CurrentUser] on the parameter of a served method, or behind one that carries "
        + "it, is not reported")]
    public void A_current_user_of_a_served_method_is_not_reported() =>
        Assert.Empty(Messages(
            Compile(Source(
                "public class B { public virtual Task Run([CurrentUser] Guid id) => Task.CompletedTask; } public class "
                + "A : B { [Authorize] " + Tool + "public override Task Run([CurrentUser] Guid id) => "
                + "Task.CompletedTask; } " + Controller + "public class C { [Get(\"x\")] public Task Run("
                + "[CurrentUser] string id) => Task.CompletedTask; }")),
            "APILITE063"));

    private const string Bodies = """
        public sealed record Inner([CurrentUser] string UserId);

        public sealed record Outer(Inner Inner, IReadOnlyList<Inner> More);

        public sealed record Unused([CurrentUser] string UserId);
        """;

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 reads [CurrentUser] in the body types of a reference that a "
        + "served call binds")]
    [InlineData(Controller + "public class Api { [Authorize] [Post(\"x\")] public Task Run(Outer body) => "
        + "Task.CompletedTask; }", "")]
    [InlineData("", Controller + "public class A { [Authorize] [Post(\"x\")] public Task Run(Outer body) => "
        + "Task.CompletedTask; }")]
    [InlineData("", HostsTools + "public class A { [Authorize] " + Tool + "public Task Run(Outer body) => "
        + "Task.CompletedTask; }")]
    public void A_current_user_in_a_bound_body_of_a_reference_is_refused(string served, string host)
    {
        var library = Named("Lib", Bodies + served);

        Assert.Equal(
            [Gate("Inner.Inner(string) (assembly Lib)", "CurrentUser", CallerValue.Replace(
                "move it there or remove it", "fix that assembly or remove the reference", StringComparison.Ordinal))],
            Messages(Plain(host, library), "APILITE063"));
    }

    [Fact(DisplayName = "[APIL-199] a body type of a reference that no served call binds is not read")]
    public void An_unbound_body_type_of_a_reference_is_not_read()
    {
        var library = Named("Lib", Bodies);

        Assert.Empty(Messages(Plain(HostsTools, library), "APILITE063"));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 reads a gate on a body type of a reference that a served call "
        + "binds")]
    [InlineData("[LibGate] public sealed record Body(string Name);", "Body (assembly Lib)")]
    [InlineData("public sealed record Body([LibGate] string Name);", "Body.Body(string) (assembly Lib)")]
    [InlineData("public sealed record Body([property: LibGate] string Name);", "Body.Name (assembly Lib)")]
    [InlineData("[LibGate] public interface IOwned { } public sealed record Body(string Name) : IOwned;",
        "IOwned (assembly Lib)")]
    public void A_gate_on_a_bound_body_of_a_reference_is_refused(string body, string carrier)
    {
        var library = Named("Lib", Declaration + body);
        var host = Controller + "public class A { [Authorize] [Post(\"x\")] public Task Run(Body body) => "
            + "Task.CompletedTask; }";

        var message = Assert.Single(Messages(Plain(host, library), "APILITE063"));

        Assert.StartsWith(
            carrier + ": the gate attribute [LibGate] is never asked: ", message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 reaches a gate through an array, or beside a type parameter, "
        + "of a bound body")]
    [InlineData("public sealed record Body(Item[] Items);", "Body")]
    [InlineData("public sealed record Body<T>(T First, Item Second);", "Body<int>")]
    public void A_gate_reached_through_a_bound_body_is_refused(string body, string bound)
    {
        var library = Named("Lib", Declaration + "public sealed record Item([LibGate] string Name); " + body);
        var host = Controller + $"public class A {{ [Authorize] [Post(\"x\")] public Task Run({bound} body) => "
            + "Task.CompletedTask; }";

        var message = Assert.Single(Messages(Plain(host, library), "APILITE063"));

        Assert.StartsWith(
            "Item.Item(string) (assembly Lib): the gate attribute [LibGate] is never asked: ", message,
            StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-199] an [McpAccess] the compiler refuses on a type does not stop the generator")]
    public void An_access_the_compiler_refuses_is_left_to_the_compiler()
    {
        var source = Source(Bound + "public class A { }");
        var compilation = GeneratorCompileHarness.Compile(
            "Gates", [GeneratorCompileHarness.Parse(source)], References,
            doesNotCompile: new GeneratorCompileHarness.Uncompilable(
                "the row puts [McpAccess] on a type", "CS0592 Attribute 'McpAccess' is not valid"));

        var run = GeneratorCompileHarness.Run(compilation, new RegistrationGenerator());

        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a Bound or Resolved [McpAccess] on a method that is no "
        + "tool")]
    [InlineData(Controller + "public class A { [Authorize] [Get(\"{tenantId}/x\")] " + Bound + "public " + ById
        + " }", "A.Run")]
    [InlineData("public class A { " + Bound + "public " + ById + " }", "A.Run")]
    [InlineData("public class A { [McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = \"k\", IdArg = "
        + "\"id\")] public " + Ret + " }", "A.Run")]
    public void An_access_on_a_method_that_is_no_tool_is_refused(string classes, string carrier) =>
        Assert.Equal([Gate(carrier, "McpAccess", ToolOnly)], Messages(Compile(Source(classes)), "APILITE063"));

    [Theory(DisplayName = "[APIL-199] an Unscoped [McpAccess], and a Bound one on a tool, are not reported")]
    [InlineData("public class A { [McpAccess(McpAccessClass.Unscoped, Reason = \"r\")] public " + ById + " }")]
    [InlineData("public class A { [Authorize] " + Bound + Tool + "public " + ById + " }")]
    [InlineData("public class B { [Authorize] " + Bound + "public virtual " + ById + " } public class A : B { "
        + "[Authorize] " + Bound + Tool + "public override " + ById + " }")]
    [InlineData("public class B { [Authorize] " + Bound + "public virtual " + ById + " } public class A : B { "
        + "[Authorize] [McpAccess(McpAccessClass.Unscoped, Reason = \"r\")] " + Tool + "public override " + ById
        + " }")]
    [InlineData("public class B { [Authorize] " + Bound + Tool + "public virtual " + ById + " } public class A : B "
        + "{ " + Bound + "public override " + ById + " }")]
    public void A_read_or_unrestricting_access_is_not_reported(string classes) =>
        Assert.Empty(Messages(Compile(Source(classes)), "APILITE063"));

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a tool with no [McpAccess] of its own behind which a "
        + "Bound one is declared")]
    [InlineData("public class B { " + Bound + "public virtual " + ById + " } public class A : B { [Authorize] "
        + Tool + "public override " + ById + " }")]
    [InlineData("public interface IR { " + Bound + ById + " } public class A : IR { [Authorize] " + Tool
        + "public " + ById + " }")]
    public void An_access_behind_a_tool_without_one_is_refused(string classes)
    {
        var compilation = Plain(HostsTools + classes);

        Assert.Equal([Gate("A.Run", "McpAccess", NoOwnAccess)], Messages(compilation, "APILITE063"));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a different [McpAccess] on an override below a served "
        + "tool")]
    public void An_access_below_a_served_tool_is_refused()
    {
        var classes = "public class B { [Authorize] " + Tool + "public virtual " + ById + " } public class A : B { "
            + Bound + "public override " + ById + " }";

        var message = Assert.Single(Messages(Plain(HostsTools + classes), "APILITE063"));

        Assert.StartsWith("A.Run: the gate attribute [McpAccess] is never asked: ", message, StringComparison.Ordinal);
    }
}
