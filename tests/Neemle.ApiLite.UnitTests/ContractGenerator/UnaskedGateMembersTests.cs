using Microsoft.CodeAnalysis;
using Xunit;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class UnaskedGateMembersTests
{
    private const string Read = "and a gate is read from the action or tool method only; put it on that method";

    private const string Unanswered = "the served method carries no gate of its own; put one on it, or remove "
        + "this one";

    private const string Replace = "; or, if this method is meant to be public, declare it with 'new' instead of "
        + "'override'";

    private const string ParameterBesideOwn = "it is on a parameter or return value, and a gate is read from the "
        + "action or tool method only, which carries its own; remove it";

    private const string Parameter = "it is on a parameter or return value, " + Read;

    private const string TheAssembly = "it is on the assembly, " + Read;

    private const string Open = """
        [assembly: ApiLiteGate(typeof(OpenGateAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]

        """;

    private const string Declared = """
        [assembly: ApiLiteGate(typeof(MidGateAttribute), Model = "tenantId", Method = nameof(MmAccess.TenantOwner))]

        """;

    private const string Family = """
        public class OpenGateAttribute : Attribute { }

        public class MidGateAttribute : OpenGateAttribute { }

        public sealed class LeafGateAttribute : MidGateAttribute { }

        """;

    private static string Derived(string gate) =>
        $"it derives from the gate attribute [{gate}], and a gate is matched by its exact class; declare it with "
        + $"[assembly: ApiLiteGate] or apply [{gate}]";

    private static string Moved(string declared, string written) =>
        $"; on the method, put [{declared}], or declare [{written}] with [assembly: ApiLiteGate] and put it there";

    private static string Matched(string gate) =>
        $"it derives from the gate attribute [{gate}], and a gate is matched by its exact class; ";

    private const string OnAType = "it is on a type, and a gate is read from a method only; put it on each action or "
        + "tool, or remove it";

    private const string OnTheAssembly = "it is on the assembly, and a gate is read from the action or tool method "
        + "only; put it on that method";

    private const string OnASignature = "it is on a parameter or return value, and a gate is read from the action or "
        + "tool method only; put it on that method";

    private static string Never(string carrier, string gate, string why) =>
        $"{carrier}: the gate attribute [{gate}] is never asked: {why}";

    private static string Action(string members) => "[ApiController(\"a\")] public class A { " + members + " }";

    private static string Tool(string members) => "public class A { [McpTool(\"g.t\")] " + members + " }";

    private const string Verb = "[Authorize] [Get(\"{tenantId}/x\")] ";

    private const string Body = "public Task Run(Guid tenantId) => Task.CompletedTask;";

    private static Diagnostic[] Extended(string classes, string gates = "") =>
        Reported(Compile(Source(Family + classes, Open + gates)));

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses an attribute that derives from a declared gate and is "
        + "not declared, wherever a gate is checked")]
    [InlineData("[ApiController(\"a\")] public class A { " + Verb + "[MidGate] " + Body + " }", "A.Run", "MidGate")]
    [InlineData("[ApiController(\"a\")] public class A { " + Verb + "[LeafGate] " + Body + " }", "A.Run", "LeafGate")]
    [InlineData("public class A { [McpTool(\"g.t\")] [MidGate] " + Body + " }", "A.Run", "MidGate")]
    [InlineData("public class A { [Authorize] [McpTool(\"g.t\")] [LeafGate] " + Body + " }", "A.Run", "LeafGate")]
    [InlineData("public class A { [McpTool(\"g.t\")] [OpenGate] [MidGate] [Authorize] " + Body + " }", "A.Run",
        "MidGate")]
    public void A_derived_gate_is_reported(string classes, string carrier, string gate)
    {
        var diagnostic = Assert.Single(Extended(classes));

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(Never(carrier, gate, Derived("OpenGate")), Message(diagnostic));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 names the nearest declared gate a derived attribute extends")]
    public void The_nearest_declared_gate_is_named()
    {
        var diagnostic = Assert.Single(Extended(Action(Verb + "[LeafGate] " + Body), Declared));

        Assert.Equal(Never("A.Run", "LeafGate", Derived("MidGate")), Message(diagnostic));
    }

    [Theory(DisplayName = "[APIL-199] a derived attribute with its own ApiLiteGate is a gate")]
    [InlineData("[ApiController(\"a\")] public class A { " + Verb + "[MidGate] " + Body + " }", Declared)]
    [InlineData("public class A { [Authorize] [McpTool(\"g.t\")] [MidGate] " + Body + " }", Declared)]
    public void A_declared_derived_attribute_is_not_reported(string classes, string gates) =>
        Assert.Empty(Extended(classes, gates));

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a derived gate on a method of no action or tool")]
    public void A_derived_gate_on_an_unrelated_method_is_reported() =>
        Assert.Equal(
            Never("A.Run", "MidGate", Matched("OpenGate") + NotServed),
            Message(Assert.Single(Extended("public class A { [MidGate] " + Body + " }"))));

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a derived gate on the assembly")]
    public void A_derived_gate_on_the_assembly_is_reported()
    {
        var compilation = Compile(Source(Family, "[assembly: MidGate]\n" + Open));

        var diagnostic = Assert.Single(Reported(compilation));

        Assert.Equal(
            Never(
                compilation.AssemblyName!, "MidGate",
                Matched("OpenGate") + OnTheAssembly + Moved("OpenGate", "MidGate")),
            Message(diagnostic));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 tells a derived gate on a type to go on the methods, where it "
        + "is then matched by its exact class")]
    [InlineData("[MidGate] public class A { }", "MidGate")]
    [InlineData("[LeafGate] public class A { }", "LeafGate")]
    public void A_derived_gate_on_a_type_is_told_to_go_on_the_methods(string classes, string gate) =>
        Assert.Equal(
            Never("A", gate, Matched("OpenGate") + OnAType + Moved("OpenGate", gate)),
            Message(Assert.Single(Extended(classes))));

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 tells a derived gate behind a served method that the served "
        + "method needs a gate of its own")]
    public void A_derived_gate_behind_a_served_method_is_told_to_put_one_on_it() =>
        Assert.Equal(
            Never("A.Run", "MidGate", Matched("OpenGate") + Unanswered + Replace),
            Message(Assert.Single(Extended("public class B { [MidGate] public virtual Task Run() => "
                + "Task.CompletedTask; } public class A : B { [McpTool(\"g.t\")] public override Task Run() => "
                + "Task.CompletedTask; }"))));

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 tells a derived gate on a parameter to go on the method")]
    public void A_derived_gate_on_a_parameter_is_told_to_go_on_the_method() =>
        Assert.Equal(
            Never("A.Run", "MidGate", Matched("OpenGate") + OnASignature),
            Message(Assert.Single(Extended("public class A { [McpTool(\"g.t\")] public Task Run([MidGate] Guid "
                + "tenantId) => Task.CompletedTask; }"))));

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate of an overridden or implemented method "
        + "that the action or tool method does not carry")]
    [InlineData("public class B { [MmOwner] public virtual Task Run(Guid tenantId) => Task.CompletedTask; } "
        + "[ApiController(\"a\")] public class A : B { " + Verb + "public override Task Run(Guid tenantId) => "
        + "Task.CompletedTask; }", "A.Run", "MmOwner", Unanswered + Replace)]
    [InlineData("public class R { [MmOwner] public virtual Task Run() => Task.CompletedTask; } public class M : R { "
        + "public override Task Run() => Task.CompletedTask; } public class A : M { [McpTool(\"g.t\")] public "
        + "override Task Run() => Task.CompletedTask; }", "A.Run", "MmOwner", Unanswered + Replace)]
    [InlineData("public class B<T> { [MmOwner] public virtual Task Run(T id) => Task.CompletedTask; } public class "
        + "A : B<Guid> { [McpTool(\"g.t\")] public override Task Run(Guid id) => Task.CompletedTask; }", "A.Run",
        "MmOwner", Unanswered + Replace)]
    [InlineData("public interface IRuns { [MmOwner] Task Run(); } public class A : IRuns { [McpTool(\"g.t\")] "
        + "public Task Run() => Task.CompletedTask; }", "A.Run", "MmOwner", Unanswered)]
    [InlineData("public interface IRuns { [MmOwner] Task Run(); } public class A : IRuns { [McpTool(\"g.t\")] Task "
        + "IRuns.Run() => Task.CompletedTask; }", "A.IRuns.Run", "MmOwner", Unanswered)]
    [InlineData("public interface IRoot { [MmOwner] Task Run(); } public interface IRuns : IRoot { } public class "
        + "A : IRuns { [McpTool(\"g.t\")] public Task Run() => Task.CompletedTask; }", "A.Run", "MmOwner", Unanswered)]
    [InlineData("public interface IRuns { [MmOwner] Task Run(); } public class B : IRuns { public virtual Task Run() "
        + "=> Task.CompletedTask; } public class A : B { [McpTool(\"g.t\")] public override Task Run() => "
        + "Task.CompletedTask; }", "A.Run", "MmOwner", Unanswered)]
    [InlineData("public interface IRuns<T> { [MmOwner] Task Run(T id); } [ApiController(\"a\")] public class A : "
        + "IRuns<Guid> { " + Verb + "public Task Run(Guid tenantId) => Task.CompletedTask; }", "A.Run", "MmOwner",
        Unanswered)]
    [InlineData("public interface IRuns { [MmOwner] Task Run(); } public class B : IRuns { [MmOwner] public virtual "
        + "Task Run() => Task.CompletedTask; } public class A : B { [McpTool(\"g.t\")] public override Task Run() => "
        + "Task.CompletedTask; }", "A.Run", "MmOwner", Unanswered)]
    public void A_gate_of_an_overridden_or_implemented_method_is_reported(
        string classes, string carrier, string gate, string why)
    {
        var diagnostic = Assert.Single(Reported(Compile(Source(classes))));

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(Never(carrier, gate, why), Message(diagnostic));
    }

    [Theory(DisplayName = "[APIL-199] an override that states another gate or argument of its own "
        + "replaces the gate behind it")]
    [InlineData("public class B { [MmKeyed(\"k\")] public virtual Task Run() => Task.CompletedTask; } public class "
        + "A : B { [Authorize] [McpTool(\"g.t\")] [MmKeyed(\"other\")] public override Task Run() => "
        + "Task.CompletedTask; }")]
    [InlineData("public class B { [MmOwner] public virtual Task Run() => Task.CompletedTask; } public class A : B "
        + "{ [Authorize] [McpTool(\"g.t\")] [MmEdit] public override Task Run() => Task.CompletedTask; }")]
    public void An_override_with_another_gate_is_not_reported(string classes) =>
        Assert.Empty(Reported(Compile(Source(classes))));

    [Theory(DisplayName = "[APIL-199] a gate the action or tool method carries itself is not reported for the method "
        + "behind it")]
    [InlineData("MmOwner", "MmOwner")]
    [InlineData("MmKeyed(\"k\")", "MmKeyed(\"k\")")]
    public void An_override_that_carries_the_same_gate_is_asked(string behind, string own)
    {
        var classes = "public interface IRuns { [" + behind + "] Task Run(); } public class B : IRuns { [" + behind
            + "] public virtual Task Run() => Task.CompletedTask; } public class A : B { [Authorize] "
            + "[McpTool(\"g.t\")] [" + own + "] public override Task Run() => Task.CompletedTask; }";

        Assert.Empty(Reported(Compile(Source(classes))));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate on a parameter or the return value of "
        + "an action or tool, and of the method behind it")]
    [InlineData("[ApiController(\"a\")] public class A { " + Verb
        + "public Task Run([MmOwner] Guid tenantId) => Task.CompletedTask; }", "A.Run", Parameter)]
    [InlineData("public class A { [Authorize] [McpTool(\"g.t\")] [MmOwner] public Task Run([MmOwner] Guid tenantId) "
        + "=> Task.CompletedTask; }", "A.Run", ParameterBesideOwn)]
    [InlineData("public class A { [McpTool(\"g.t\")] [return: MmOwner] public Task Run() => Task.CompletedTask; }",
        "A.Run", Parameter)]
    [InlineData("public class B { public virtual Task Run([MmOwner] Guid id) => Task.CompletedTask; } public class "
        + "A : B { [McpTool(\"g.t\")] public override Task Run(Guid id) => Task.CompletedTask; }", "A.Run",
        Unanswered + Replace)]
    [InlineData("public interface IRuns { Task Run([MmOwner] Guid id); } public class A : IRuns { "
        + "[McpTool(\"g.t\")] public Task Run(Guid id) => Task.CompletedTask; }", "A.Run", Unanswered)]
    public void A_gate_on_a_parameter_is_reported(string classes, string carrier, string why)
    {
        var diagnostic = Assert.Single(Reported(Compile(Source(classes))));

        Assert.Equal(Never(carrier, "MmOwner", why), Message(diagnostic));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate on the assembly of the compilation, at "
        + "the attribute")]
    public void A_gate_on_the_assembly_is_reported()
    {
        var source = Source(Action(Verb + Body), "[assembly: MmOwner]\n");
        var compilation = Compile(source);

        var diagnostic = Assert.Single(Reported(compilation));

        Assert.Equal(Never(compilation.AssemblyName!, "MmOwner", TheAssembly), Message(diagnostic));
        Assert.Equal("MmOwner", Marked(source, diagnostic));
    }

    private const string NotServed = "it is not on an action or tool the generator serves (a verb or [McpTool] is "
        + "not inherited), " + Read + ", or remove it";

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate on a method or parameter that leads to "
        + "no action or tool")]
    [InlineData("public interface IRuns { [MmOwner] Task Run([MmOwner] Guid id); } public class A : IRuns { "
        + "[MmOwner] public Task Run([MmOwner] Guid id) => Task.CompletedTask; }",
        new[] { "A.Run:N", "A.Run:P", "IRuns.Run:N", "IRuns.Run:P" })]
    [InlineData("public interface IRuns { [MmOwner] Task Run(); } public class A : IRuns { public Task Run() => "
        + "Task.CompletedTask; [McpTool(\"g.t\")] public Task Other() => Task.CompletedTask; }",
        new[] { "IRuns.Run:N" })]
    [InlineData("public class B { [MmOwner] public Task Run() => Task.CompletedTask; } public class A : B { "
        + "[McpTool(\"g.t\")] public new Task Run() => Task.CompletedTask; }", new[] { "B.Run:N" })]
    [InlineData("public class A { [McpTool(\"g.t\")] public Task Run() => Task.CompletedTask; [MmOwner] public Task "
        + "Help([MmOwner] int x) => Task.CompletedTask; }", new[] { "A.Help:N", "A.Help:P" })]
    public void An_unrelated_method_is_refused(string classes, string[] places)
    {
        var expected = places
            .Select(place => place.Split(':'))
            .Select(place => Never(place[0], "MmOwner", place[1] == "N" ? NotServed : Parameter));

        Assert.Equal(expected, Reported(Compile(Source(classes))).Select(Message).Order(StringComparer.Ordinal));
    }

    [Fact(DisplayName = "[APIL-199] APILITE063 points at the attribute it refuses")]
    public void The_refusal_points_at_the_attribute()
    {
        var source = Source(Tool("public Task Run([MmOwner] Guid id) => Task.CompletedTask;"));

        Assert.Equal("MmOwner", Marked(source, Assert.Single(Reported(Compile(source)))));
    }
}
