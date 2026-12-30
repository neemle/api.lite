using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class SweptAccessTests
{
    private const string Read = "and a gate is read from the action or tool method only; put it on that method";

    internal const string Unanswered = "the served method carries no gate of its own; put one on it, or remove "
        + "this one";

    private const string NoPermission = "the served method carries no permission of its own; put one on it, or "
        + "remove this one";

    private const string Replace = "; or, if this method is meant to be public, declare it with 'new' instead of "
        + "'override'";

    private const string BesideOwn = "it is not on an action or tool the generator serves (a verb or [McpTool] is "
        + "not inherited), and a gate is read from the action or tool method only, which carries its own; remove it";

    internal const string Signature = "it is on a parameter or return value, " + Read;

    internal const string NotServed = "it is not on an action or tool the generator serves (a verb or [McpTool] is "
        + "not inherited), " + Read + ", or remove it";

    private const string OnAType = "it is on a type, and a gate is read from a method only; put it on each action or "
        + "tool, or remove it";

    private const string Ret = "Task Run() => Task.CompletedTask;";

    private const string Kept = "public override " + Ret;

    private const string Base = "public class B { [McpTool(\"g.t\")] public virtual " + Ret + " } ";

    private const string Verb = "[Authorize] [Get(\"{tenantId}/x\")] ";

    private const string ByTenant = "Task Run(Guid tenantId) => Task.CompletedTask;";

    internal static string Never(string carrier, string gate, string why) =>
        $"{carrier}: the gate attribute [{gate}] is never asked: {why}";

    private static void Refused(string classes, string carrier, string gate, string why, string marked)
    {
        var source = Source(classes);

        var diagnostic = Assert.Single(Reported(Compile(source)));

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(Never(carrier, gate, why), Message(diagnostic));
        Assert.Equal(marked, Marked(source, diagnostic));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate on a declaration no served method "
        + "carries it from, at the attribute")]
    [InlineData(Base + "public class A : B { [MmOwner] " + Kept + " }", "A.Run")]
    [InlineData("[ApiController(\"a\")] public class B { " + Verb + "public virtual " + ByTenant + " } "
        + "[ApiController(\"b\")] public class A : B { [MmOwner] public override " + ByTenant + " }", "A.Run")]
    [InlineData("public class A { [MmOwner] public A() { } }", "A.A()")]
    [InlineData("public class A { public int P { [MmOwner] get; set; } }", "A.P.get")]
    [InlineData("public class A { [MmOwner] public int F = 0; }", "A.F")]
    [InlineData("public class A { [MmOwner] public int P { get; set; } }", "A.P")]
    [InlineData("public class A { [MmOwner] public event Action E = null!; public void R() => E(); }", "A.E")]
    [InlineData("public class A { [McpTool(\"g.t\")] public Task Run() { Func<int> f = [MmOwner] () => 1; f(); "
        + "return Task.CompletedTask; } }", "A.Run (lambda)")]
    [InlineData("public class A { [McpTool(\"g.t\")] public Task Run() { [MmOwner] void Local() { } Local(); "
        + "return Task.CompletedTask; } }", "A.Run.Local")]
    [InlineData("public enum A { [MmOwner] One }", "A.One")]
    [InlineData("public class B { [McpTool(\"g.t\")] public " + Ret + " } public class A : B { [MmOwner] public new "
        + Ret + " }", "A.Run")]
    [InlineData("public interface IG { Task Run(); } public class A : IG { [McpTool(\"g.t\")] public " + Ret
        + " [MmOwner] Task IG.Run() => Run(); }", "A.IG.Run")]
    public void A_gate_outside_the_served_method_is_refused(string classes, string carrier) =>
        Refused(classes, carrier, "MmOwner", NotServed, "MmOwner");

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 binds the attribute class, so an alias of a declared gate is "
        + "refused like its name")]
    public void An_alias_of_a_gate_is_refused() =>
        Refused(
            "namespace N { using G = global::MmOwnerAttribute; public class A { [G] public " + Ret + " } }",
            "N.A.Run", "MmOwner", NotServed, "G");

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses an override that changes the argument of the gate the "
        + "served method carries")]
    public void A_changed_argument_on_an_override_is_refused() =>
        Refused(
            "public class B { [McpTool(\"g.t\")] [MmKeyed(\"k\")] public virtual " + Ret
            + " } public class A : B { [MmKeyed(\"other\")] " + Kept + " }",
            "A.Run", "MmKeyed", BesideOwn, "MmKeyed(\"other\")");

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 reads an interface a derived class declares for an inherited "
        + "tool")]
    public void A_gate_of_an_interface_a_derived_class_adds_is_refused() =>
        Refused(
            "public interface IG { [MmOwner] Task Run(); } public class B { [McpTool(\"g.t\")] public " + Ret
            + " } public class A : B, IG { }",
            "B.Run", "MmOwner", Unanswered, "MmOwner");

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a gate of a served method that a served override does "
        + "not carry")]
    public void A_served_base_gate_a_served_override_drops_is_refused() =>
        Refused(
            "public class B { [McpTool(\"g.b\")] [Authorize] [MmOwner] public virtual " + Ret
            + " } public class A : B { [McpTool(\"g.a\")] [Authorize] " + Kept + " }",
            "A.Run", "MmOwner", "the served method carries no gate of its own; put one on it" + Replace, "MmOwner");

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 names only the served override that drops the gate of the two "
        + "that share a base")]
    public void One_of_two_overrides_that_drops_the_gate_is_named() =>
        Refused(
            "public class B { [MmOwner] public virtual " + Ret + " } public class A : B { [McpTool(\"g.a\")] "
            + "[Authorize] [MmOwner] " + Kept + " } public class C : B { [McpTool(\"g.c\")] " + Kept + " }",
            "C.Run", "MmOwner", Unanswered + Replace, "MmOwner");

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses [RequirePermission] anywhere the served method does "
        + "not carry the same permission")]
    [InlineData("public class B { [RequirePermission(\"p\")] public virtual " + Ret + " } public class A : B { "
        + "[McpTool(\"g.t\")] " + Kept + " }", "A.Run", NoPermission + Replace)]
    [InlineData("public interface IG { [RequirePermission(\"p\")] Task Run(); } public class A : IG { "
        + "[McpTool(\"g.t\")] public " + Ret + " }", "A.Run", NoPermission)]
    [InlineData("public class A { [RequirePermission(\"p\")] public " + Ret + " }", "A.Run", NotServed)]
    public void A_permission_no_served_method_reads_is_refused(string classes, string carrier, string why) =>
        Refused(classes, carrier, "RequirePermission", why, "RequirePermission(\"p\")");

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate on an enum or a delegate")]
    [InlineData("[MmOwner] public enum A { One }")]
    [InlineData("[MmOwner] public delegate void A();")]
    public void A_gate_on_another_type_is_refused(string classes) =>
        Refused(classes, "A", "MmOwner", OnAType, "MmOwner");

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate on the module")]
    public void A_gate_on_the_module_is_refused()
    {
        var source = Source("public class A { }", "[module: MmOwner]\n");
        var compilation = Compile(source);

        var diagnostic = Assert.Single(Reported(compilation));

        Assert.Equal(Never(compilation.AssemblyName!, "MmOwner", "it is on the module, " + Read), Message(diagnostic));
        Assert.Equal("MmOwner", Marked(source, diagnostic));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a gate on the return value of a local function")]
    public void A_gate_on_a_local_return_value_is_refused() =>
        Refused(
            "public class A { public void R() { [return: MmOwner] int Local() => 1; Local(); } }",
            "A.R.Local", "MmOwner", Signature, "MmOwner");

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate on a signature that is no served "
        + "method's own")]
    [InlineData("[return: MmOwner] public delegate int A();", "A.Invoke()")]
    [InlineData("public class A { public int this[[MmOwner] int i] => i; }", "A.this[int]")]
    [InlineData("public partial class A { [McpTool(\"g.t\")] public partial Task Run(Guid id); } public partial class "
        + "A { public partial Task Run([MmOwner] Guid id) => Task.CompletedTask; }", "A.Run")]
    [InlineData("public class B { [McpTool(\"g.t\")] public virtual Task Run(Guid id) => Task.CompletedTask; } public "
        + "class A : B { public override Task Run([MmOwner] Guid id) => Task.CompletedTask; }", "A.Run")]
    public void A_gate_on_another_signature_is_refused(string classes, string carrier) =>
        Refused(classes, carrier, "MmOwner", Signature, "MmOwner");

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses a declared gate that C# drops because its target is not "
        + "valid on the served method")]
    public void A_gate_with_an_ignored_target_is_refused() =>
        Refused(
            "public class A { [McpTool(\"g.t\")] [field: MmOwner] public " + Ret + " }",
            "A.Run", "MmOwner", NotServed, "MmOwner");

    private static readonly GeneratorCompileHarness.Uncompilable Misplaced = new(
        "the row puts attributes where C# allows none",
        "CS0592 Attribute 'Authorize' is not valid",
        "CS0592 Attribute 'CurrentUser' is not valid",
        "CS7014 Attributes are not valid in this context");

    [Fact(DisplayName = "[APIL-199] APILITE063 does not crash on an attribute that stands where C# allows none")]
    public void An_attribute_where_none_may_stand_is_skipped()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "Broken" + Guid.NewGuid().ToString("N"),
                Source(
                    "public class A { void M() { [MmOwner] var x = 1; } public int this[[CurrentUser] int i] => i; "
                    + "[CurrentUser] public void N() { } }",
                    "[assembly: Authorize]\n"),
                References,
                doesNotCompile: Misplaced),
            new RegistrationGenerator());

        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "CS8785");
        Assert.Equal(
            Never("A.this[int]", "CurrentUser", "it is read only on a parameter of an action or [McpTool] method; "
                + "anywhere else the parameter gets what its caller passes, for a request body the client's value; "
                + "move it there or remove it"),
            Message(Assert.Single(run.Diagnostics, d => d.Id == "APILITE063")));
    }

    [Theory(DisplayName = "[APIL-199] APILITE063 stays quiet for a declaration that the served method repeats and "
        + "for an attribute of no gate")]
    [InlineData("public class B { [McpTool(\"g.t\")] [Authorize] [MmKeyed(\"k\")] public virtual " + Ret
        + " } public class A : B { [MmKeyed(\"k\")] " + Kept + " }")]
    [InlineData("public class B { [RequirePermission(\"p\")] public virtual " + Ret + " } public class A : B { "
        + "[McpTool(\"g.t\")] [RequirePermission(\"p\")] " + Kept + " }")]
    [InlineData("public class B { public virtual Task Run([MmOwner] Guid id) => Task.CompletedTask; } public class "
        + "A : B { [Authorize] [McpTool(\"g.t\")] [MmOwner] public override Task Run(Guid id) => "
        + "Task.CompletedTask; }")]
    [InlineData("public sealed class MarkAttribute : Attribute { } public class A { [Mark] public A() { } }")]
    [InlineData("public class A { [McpTool(\"g.t\")] [RequirePermission(\"p\")] public " + Ret + " }")]
    [InlineData("public partial class A { [McpTool(\"g.t\")] public partial Task Run(); } public partial class A { "
        + "[Authorize] [MmOwner] public partial " + Ret + " }")]
    [InlineData("public class B { [McpTool(\"g.b\")] public virtual " + Ret + " } public class A : B { [Authorize] "
        + "[McpTool(\"g.a\")] [MmOwner] " + Kept + " }")]
    [InlineData("public interface IG { static int N() => 0; } public class A : IG { [McpTool(\"g.t\")] [Authorize] "
        + "[MmOwner] public " + Ret + " }")]
    [InlineData("public class B { [McpTool(\"g.t\")] public " + Ret + " } public class A : B { public override string "
        + "ToString() => \"a\"; }")]
    public void A_carried_declaration_is_not_reported(string classes) =>
        Assert.Empty(Reported(Compile(Source(classes))));
}
