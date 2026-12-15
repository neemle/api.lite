using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.AccessRows;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ReplacedDeclarationTests
{
    private const string Uncarried = "it is on an overridden, implemented or overriding declaration, and the served "
        + "method does not carry it; put it on that method";

    private const string Contract = "; or, if this method is meant to be public, remove [Authorize] from the "
        + "declaration behind it";

    private const string HasOwn = "it is not on an action or tool the generator serves (a verb or [McpTool] is not "
        + "inherited), and a gate is read from the action or tool method only, which carries its own; remove it";

    private const string User = "\"00000000-0000-0000-0000-000000000009\"";

    private const string Caller = "00000000-0000-0000-0000-000000000009";

    private const string Kept = "public override " + ById;

    private static string Base(string attributes) =>
        "[ApiController(\"b\")] public class B { [Authorize] [Get(\"{tenantId}/x\")] " + attributes
        + " public virtual Task<IResult> Run(Guid tenantId) => null!; } ";

    private static string Override(string attributes) =>
        "[ApiController(\"a\")] public class A : B { [Authorize] [Get(\"{tenantId}/x\")] " + attributes
        + " public override Task<IResult> Run(Guid tenantId) => null!; }";

    private static string Member(string attributes, string name, string tool) =>
        $"[Authorize] [McpTool(\"{tool}\")] {attributes} public {name} " + ById;

    [Theory(DisplayName = "[APIL-199] an override that states its own gate or permission replaces the one behind "
        + "it, whatever its class or argument")]
    [InlineData("[MmOwner]", "[MmKeyed(\"a\")]")]
    [InlineData("[MmKeyed(\"a\")]", "[MmKeyed(\"b\")]")]
    [InlineData("[RequirePermission(\"items.read\")]", "[RequirePermission(\"archive.read\")]")]
    [InlineData("[MmOwner] [RequirePermission(\"a\")]", "[MmKeyed(\"a\")] [RequirePermission(\"b\")]")]
    public void An_override_with_its_own_is_not_reported(string behind, string own)
    {
        Assert.Empty(Messages(Compile(Source(Base(behind) + Override(own))), "APILITE063"));
        Assert.Empty(Messages(
            Compile(Source(ServedLibraryTests.HostsTools + "public class B { " + Member(behind, "virtual", "b.x")
                + " } public class A : B { " + Member(own, "override", "a.x") + " }")),
            "APILITE063"));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a served method with no gate or permission of its "
        + "own behind which one is declared, or with only the other kind")]
    [InlineData("[MmOwner]", "", "MmOwner", "gate")]
    [InlineData("[RequirePermission(\"p\")]", "", "RequirePermission", "permission")]
    [InlineData("[MmOwner]", "[RequirePermission(\"p\")]", "MmOwner", "gate")]
    [InlineData("[RequirePermission(\"p\")]", "[MmOwner]", "RequirePermission", "permission")]
    public void An_override_without_its_own_is_refused(string behind, string own, string gate, string kind)
    {
        var classes = "public class B { [McpTool(\"b.x\")] [Authorize] " + behind + " public virtual " + ById
            + " } public class A : B { " + Tool + "[Authorize] " + own + " " + Kept + " }";

        Assert.Equal(
            [Gate("A.Run", gate, $"the served method carries no {kind} of its own; put one on it" + Public)],
            Messages(Compile(Source(classes)), "APILITE063"));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 does not advise 'new' for a declaration on an abstract method "
        + "or an interface")]
    [InlineData("public interface IR { [MmOwner] " + ById + " } public class A : IR { [Authorize] " + Tool
        + "public " + ById + " }")]
    [InlineData("public interface IR { Task Run([MmOwner] Guid tenantId); } public class A : IR { [Authorize] "
        + Tool + "public " + ById + " }")]
    [InlineData("public abstract class B { [MmOwner] public abstract Task Run(Guid tenantId); } public class A : B "
        + "{ [Authorize] " + Tool + Kept + " }")]
    public void A_contract_gate_without_an_own_one_is_refused(string classes) =>
        Assert.Equal(
            [Gate("A.Run", "MmOwner", NoneOfItsOwn("gate"))],
            Messages(Compile(Source(classes)), "APILITE063"));

    [Fact(DisplayName = "[SEC][APIL-199] a derived class that no declaration names answers no gate behind")]
    public void An_undeclared_class_is_no_answer()
    {
        var classes = "public sealed class MineAttribute : MmUnsealedAttribute { } public class MmUnsealedAttribute : "
            + "Attribute { } public class B { [MmOwner] public virtual " + ById + " } public class A : B { " + Tool
            + "[Authorize] [Mine] " + Kept + " }";
        const string declaration = """
            [assembly: ApiLiteGate(typeof(MmUnsealedAttribute), Model = "tenantId",
                Method = nameof(MmAccess.TenantOwner))]

            """;

        var reported = Messages(Compile(Source(classes, declaration)), "APILITE063");

        Assert.Equal(2, reported.Length);
        Assert.Contains(Gate("A.Run", "MmOwner", NoneOfItsOwn("gate") + Public), reported);
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 keeps the same class and argument rule for a declaration below "
        + "the served method, and does not advise a second gate")]
    public void A_different_gate_below_a_served_base_is_refused()
    {
        var classes = "public class B { [Authorize] [McpTool(\"b.x\")] [MmOwner] public virtual " + ById
            + " } public class A : B { [MmKeyed(\"a\")] " + Kept + " }";

        Assert.Equal(
            [Gate("A.Run", "MmKeyed", HasOwn)], Messages(Compile(Source(classes)), "APILITE063"));
    }

    [Theory(DisplayName = "[SEC][APIL-199] a gate behind a parameter is answered by the served method's gate, and "
        + "its absence is refused")]
    [InlineData("[MmKeyed(\"a\")]", "")]
    [InlineData("", "gate")]
    public void A_parameter_gate_behind_follows_the_gate_kind(string own, string refused)
    {
        var classes = "public class B { public virtual Task Run([MmOwner] Guid tenantId) => Task.CompletedTask; } "
            + "public class A : B { " + Tool + "[Authorize] " + own + " " + Kept + " }";

        Assert.Equal(
            refused.Length == 0 ? [] : [Gate("A.Run", "MmOwner", NoneOfItsOwn(refused) + Public)],
            Messages(Compile(Source(classes)), "APILITE063"));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 tells a parameter gate on an override below a served base "
        + "whether that base carries its own")]
    [InlineData("[MmOwner]", ", which carries its own; remove it")]
    [InlineData("", "; put it on that method")]
    public void A_parameter_gate_below_a_served_base_is_refused(string served, string remedy)
    {
        var classes = "public class B { [Authorize] [McpTool(\"b.x\")] " + served + " public virtual " + ById
            + " } public class A : B { public override Task Run([MmKeyed(\"a\")] Guid tenantId) => "
            + "Task.CompletedTask; }";
        const string why = "it is on a parameter or return value, and a gate is read from the action or tool method "
            + "only";

        Assert.Equal([Gate("A.Run", "MmKeyed", why + remedy)], Messages(Compile(Source(classes)), "APILITE063"));
    }

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 reads the interface behind each served method of one type")]
    public void Each_served_method_of_a_type_reads_its_interface()
    {
        var classes = "public interface IR { [MmOwner] Task One(Guid tenantId); [MmOwner] Task Two(Guid tenantId); } "
            + "public class A : IR { [Authorize] [McpTool(\"a.one\")] public Task One(Guid tenantId) => "
            + "Task.CompletedTask; [Authorize] [McpTool(\"a.two\")] public Task Two(Guid tenantId) => "
            + "Task.CompletedTask; }";

        Assert.Equal(
            [Gate("A.One", "MmOwner", NoneOfItsOwn("gate")), Gate("A.Two", "MmOwner", NoneOfItsOwn("gate"))],
            Messages(Compile(Source(classes)), "APILITE063"));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 names 'new' or the removal when [Authorize] stands behind a "
        + "public served method")]
    [InlineData("public class B { [Authorize] public virtual " + Ret + " } public class A : B { " + Tool
        + "public override " + Ret + " }", Public)]
    [InlineData("public interface IR { [Authorize] " + Ret + " } public class A : IR { " + Tool + "public " + Ret
        + " }", Contract)]
    [InlineData("public abstract class B { [Authorize] public abstract Task Run(); } public class A : B { " + Tool
        + "public override " + Ret + " }", Contract)]
    public void A_public_override_of_an_authorized_method_is_refused(string classes, string remedy) =>
        Assert.Equal(
            [Gate("A.Run", "Authorize", Uncarried + remedy)],
            Messages(Compile(Source(classes)), "APILITE063"));

    [Fact(DisplayName = "[APIL-199] a public method declared with 'new' over an authorized one is served public "
        + "with no diagnostic")]
    public void A_new_method_is_served_public()
    {
        var classes = "public class B { [Authorize] public virtual " + Ret + " } " + Controller
            + "public class A : B { [Get(\"x\")] public new Task<IResult> Run() => null!; }";

        var run = GeneratorCompileHarness.Run(
            Compile(Source(classes)), new ApiGenerator(), new RegistrationGenerator());

        Assert.DoesNotContain(run.Diagnostics, d => d.Id.StartsWith("APILITE06", StringComparison.Ordinal));
        Assert.DoesNotContain("IAuthenticator", run.Text("ApiLite.Endpoints.g.cs"), StringComparison.Ordinal);
    }

    private static string RestAction(string type, string prefix, string modifier, string attributes) =>
        $"[ApiController(\"{prefix}\")] public class {type} {{ [Authorize] [Get(\"{{tenantId}}/x\")] {attributes} "
        + $"public {modifier} Task<IResult> Run(Guid tenantId) => Task.FromResult(Results.Text(\"ran\")); }}";

    private static string McpMember(string tool, string modifier, string attributes) =>
        "[Authorize] [McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\")] "
        + $"[McpTool(\"{tool}\", Description = \"d\", Mask = \"m\", View = typeof(View), Serialized = typeof(Json))] "
        + $"{attributes} public {modifier} Task<Outcome<Thing>> Run(Guid tenantId) => "
        + "Task.FromResult(Outcome<Thing>.Ok(new Thing(\"ran\")));";

    private const string Declarations = PlacementRun.Model + PlacementRun.Gates;

    [Theory(DisplayName = "[SEC][APIL-199] the override's own gate or permission is the one asked, over a source "
        + "base and over a referenced one")]
    [InlineData("[Keep]", "[Other]", "other", false)]
    [InlineData("[Keep]", "[Other]", "other", true)]
    [InlineData("[RequirePermission(\"items.read\")]", "[RequirePermission(\"archive.read\")]",
        "reach,permission:archive.read", false)]
    [InlineData("[RequirePermission(\"items.read\")]", "[RequirePermission(\"archive.read\")]",
        "reach,permission:archive.read", true)]
    public async Task The_override_is_asked_its_own(string behind, string own, string asked, bool referenced)
    {
        var bases = RestAction("Base", "b", "virtual", behind) + "public class Tools { "
            + McpMember("b.x", "virtual", behind) + " }";
        var overrides = RestAction("Leaf", "a", "override", own).Replace(
            "class Leaf", "class Leaf : Base", StringComparison.Ordinal)
            + " public class More : Tools { " + McpMember("a.x", "override", own) + " }"
            + " [McpToolHost] public partial class Host : McpHost;";
        var library = referenced ? PlacementRun.Build("Lib", Declarations + bases) : null;
        var host = library is null
            ? PlacementRun.Build("Host", Declarations + bases + overrides)
            : PlacementRun.Build("Host", Declarations + overrides, library);
        Assert.Empty(host.Errors);
        var loaded = new PlacementRun.Loaded(host);

        var rest = await loaded.RestAsync(host, "/a/{tenantId}/x", Caller);
        var mcp = await loaded.McpAsync(host, "a.x", $$"""{"tenantId":{{User}}}""", Caller);

        Assert.Equal((403, true), (rest.Status, mcp.IsError));
        var questions = asked.Split(',');
        Assert.Equal([.. questions, .. questions], loaded.Asked);
    }
}
