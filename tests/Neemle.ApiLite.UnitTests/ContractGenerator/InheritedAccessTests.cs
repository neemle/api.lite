using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.ServedLibraryTests;
using static Neemle.ApiLite.Tests.SweptAccessTests;
using static Neemle.ApiLite.Tests.UnaskedGateTests;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class InheritedAccessTests
{
    private const string Uncarried = "it is on an overridden, implemented or overriding declaration, and the served "
        + "method does not carry it; put it on that method";

    private const string Replace = "; or, if this method is meant to be public, declare it with 'new' instead of "
        + "'override'";

    private const string Remove = "; or, if this method is meant to be public, remove [Authorize] from the "
        + "declaration behind it";

    private const string NobodyAsked = "the tool authenticates nobody, so its model is never asked; add [Authorize], "
        + "or replace its [McpAccess] with [McpAccess(McpAccessClass.Unscoped, Reason = ...)]";

    private const string Ret = "Task Run() => Task.CompletedTask;";

    private const string Kept = "public override " + Ret;

    private const string Tool = "[McpTool(\"g.t\")] ";

    private const string Get = "[Get(\"x\")] ";

    private const string Controller = "[ApiController(\"a\")] ";

    private const string ById = "Task Run(Guid id) => Task.CompletedTask;";

    private const string ByCaller = "Task Run([CurrentUser] Guid id) => Task.CompletedTask;";

    private static void Refused(string classes, string carrier, string name, string remedy = "")
    {
        var source = Source(classes);

        var diagnostic = Assert.Single(Reported(Compile(source)));

        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(Never(carrier, name, Uncarried + remedy), Message(diagnostic));
        Assert.Equal(name, Marked(source, diagnostic));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses [Authorize] behind or below a public served method")]
    [InlineData("public class B { [Authorize] public virtual " + Ret + " } public class A : B { " + Tool + Kept
        + " }", "A.Run", Replace)]
    [InlineData("public class B { [Authorize] public virtual " + Ret + " } " + Controller + "public class A : B { "
        + Get + Kept + " }", "A.Run", Replace)]
    [InlineData("public interface IR { [Authorize] Task Run(); } public class A : IR { " + Tool + "public " + Ret
        + " }", "A.Run", Remove)]
    [InlineData("public interface IR { [Authorize] Task Run(); } " + Controller + "public class A : IR { " + Get
        + "public " + Ret + " }", "A.Run", Remove)]
    [InlineData("public class B { " + Tool + "public virtual " + Ret + " } public class A : B { [Authorize] " + Kept
        + " }", "B.Run", "")]
    [InlineData(Controller + "public class B { " + Get + "public virtual " + Ret + " } public class A : B { "
        + "[Authorize] " + Kept + " }", "B.Run", "")]
    public void An_authorize_the_public_served_method_lacks_is_refused(
        string classes, string carrier, string remedy) =>
        Refused(classes, carrier, "Authorize", remedy);

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses [Authorize] on a deriving class that declares nothing")]
    [InlineData("public class B { " + Tool + "public " + Ret + " } [Authorize] public class A : B { }")]
    [InlineData(Controller + "public class B { " + Get + "public " + Ret + " } [Authorize] public class A : B { }")]
    public void An_authorize_on_an_inert_deriving_class_is_refused(string classes)
    {
        var source = Source(classes);

        var diagnostic = Assert.Single(Reported(Compile(source)));

        Assert.Equal(Never("A", "Authorize", Inert("A", "B.Run")), Message(diagnostic));
        Assert.Equal("Authorize", Marked(source, diagnostic));
    }

    private static string Inert(string derived, string action) =>
        $"{derived} declares no action or tool of its own, and a verb or [McpTool] is not inherited, so it protects "
        + $"nothing and {action} stays public; remove it from {derived}, or declare on {derived} the action or tool it "
        + "is to protect";

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses [CurrentUser] behind or below a served method whose "
        + "parameter lacks it, authenticated or not")]
    [InlineData("public class B { public virtual " + ByCaller + " } public class A : B { " + Tool
        + "public override " + ById + " }", "A.Run")]
    [InlineData("public interface IR { Task Run([CurrentUser] Guid id); } public class A : IR { [Authorize] " + Tool
        + "public " + ById + " }", "A.Run")]
    [InlineData("public class B { " + Tool + "[Authorize] public virtual " + ById + " } public class A : B { "
        + "public override " + ByCaller + " }", "B.Run")]
    [InlineData("public class B { public virtual " + ByCaller + " } " + Controller + "public class A : B { "
        + "[Authorize] " + Get + "public override " + ById + " }", "A.Run")]
    public void A_current_user_the_served_parameter_lacks_is_refused(string classes, string carrier) =>
        Refused(classes, carrier, "CurrentUser");

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 names every served method that lacks the [CurrentUser] of the "
        + "base it shares")]
    public void Every_served_method_that_lacks_a_current_user_is_named()
    {
        var reported = Reported(Compile(Source(
            "public class B { public virtual " + ByCaller + " } public class A : B { " + Tool + "public override "
            + ById + " } public class C : B { [McpTool(\"g.c\")] public override " + ById + " }")));

        Assert.Equal(
            [Never("A.Run", "CurrentUser", Uncarried), Never("C.Run", "CurrentUser", Uncarried)],
            reported.Select(Message).Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses [CurrentPat] behind or below a served method whose "
        + "parameter lacks it")]
    [InlineData("public class B { public virtual Task Run([CurrentPat] McpCaller c) => Task.CompletedTask; } public "
        + "class A : B { [Authorize] " + Tool + "public override Task Run(McpCaller c) => Task.CompletedTask; }",
        "A.Run")]
    [InlineData(Controller + "public class B { " + Get + "public virtual Task Run(McpCaller c) => "
        + "Task.CompletedTask; } public class A : B { public override Task Run([CurrentPat] McpCaller c) => "
        + "Task.CompletedTask; }", "B.Run")]
    public void A_current_pat_the_served_parameter_lacks_is_refused(string classes, string carrier) =>
        Refused(classes, carrier, "CurrentPat");

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 reads [Authorize] behind a public method through a reference")]
    [InlineData("public class Root { [Authorize] public virtual " + Ret + " }",
        "public class H : Root { [McpTool(\"h.run\")] " + Kept + " }", "H.Run", Replace)]
    [InlineData("public class Root { [McpTool(\"l.run\")] public virtual " + Ret + " } public class Tools : Root { "
        + "[Authorize] " + Kept + " }", "", "Root.Run (assembly Lib)", Reference)]
    [InlineData("public class Root { [McpTool(\"l.run\")] public virtual " + Ret + " }",
        "public class H : Root { [Authorize] " + Kept + " }", "Root.Run (assembly Lib)", Reference)]
    public void An_authorize_through_a_reference_is_refused(
        string library, string host, string carrier, string remedy)
    {
        var compilation = Compile(Source(HostsTools + host), Image(Library(library)));

        var diagnostic = Assert.Single(Reported(compilation));

        Assert.Equal(Never(carrier, "Authorize", Uncarried + remedy), Message(diagnostic));
    }

    [Theory(DisplayName = "[APIL-199] APILITE063 is quiet where the served method carries the attribute, where the "
        + "base class holds [Authorize] and where no served method is near")]
    [InlineData("public class B { [Authorize] public virtual " + ByCaller + " } public class A : B { [Authorize] "
        + Tool + "public override " + ByCaller + " }")]
    [InlineData("public class B { [Authorize] public virtual " + Ret + " } [Authorize] public class A : B { " + Tool
        + Kept + " }")]
    [InlineData("public class B { [Authorize] public virtual " + Ret + " } public class A : B { " + Tool
        + "[RequirePermission(\"p\")] " + Kept + " }")]
    [InlineData("public class B { [Authorize] public virtual " + ById + " } public class A : B { " + Tool
        + "public override " + ByCaller + " }")]
    [InlineData("[Authorize] public class B { } public class A : B { " + Tool + "public " + Ret + " }")]
    [InlineData(Controller + "public class B { " + Get + "public virtual " + Ret + " } [ApiController(\"b\")] "
        + "[Authorize] public class A : B { " + Get + Kept + " }")]
    public void A_carried_or_unrelated_attribute_is_not_reported(string classes) =>
        Assert.Empty(Reported(Compile(Source(classes))));

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses [Authorize] where it protects no served call")]
    [InlineData("public class B { " + Tool + "[Authorize] public " + Ret + " } [Authorize] public class A : B { }",
        "A", "class")]
    [InlineData("public class A { [Authorize] public " + Ret + " " + Tool + "public Task O() => Task.CompletedTask; "
        + "}", "A.Run", "method")]
    public void An_authorize_no_served_call_reads_is_refused(string classes, string carrier, string what) =>
        Assert.Equal(
            [
                Never(carrier, "Authorize", "it is not on an action or tool the generator serves, so ApiLite protects "
                    + $"no call of this {what}; protect the mapping yourself, serve it as an [ApiController] action "
                    + "with [Authorize], or put [Authorize] on the action or tool that calls it, and then remove this "
                    + "one"),
            ],
            Reported(Compile(Source(classes))).Select(Message));

    [Fact(DisplayName = "[SEC][APIL-199] APILITE063 refuses [Authorize] on an inert deriving class through a "
        + "reference")]
    public void An_inert_deriving_class_of_a_reference_is_refused()
    {
        var library = Image(Library(
            "public class Root { [McpTool(\"l.run\")] public " + Ret + " } [Authorize] public class Leaf : Root { }"));

        var diagnostic = Assert.Single(Reported(Compile(Source(HostsTools), library)));

        Assert.Equal(
            Never("Leaf (assembly Lib)", "Authorize", Inert("Leaf", "Root.Run (assembly Lib)")
                + "; fix that assembly or remove the reference"),
            Message(diagnostic));
    }

    private static ModelMcpRun.Built Open(string attributes, string access, string parameter) =>
        ModelMcpRun.Compile(ModelMcpHosts.Source($$"""
            public class Open
            {
                {{attributes}}
                [McpAccess({{access}})]
                [McpTool("g.open", Description = "d", Mask = "Masked", {{ModelMcpRun.Tool}})]
                public Task<Outcome<Thing>> Run(Guid {{parameter}}) => Act.Run();
            }
            """));

    private const string Bound = "McpAccessClass.Bound, Model = \"tenantId\", Arg = \"tenantId\"";

    private const string Resolved =
        "McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"id\"";

    [Theory(DisplayName = "[SEC][APIL-199] APILITE063 refuses a public tool whose access is Bound or Resolved")]
    [InlineData(Bound, "tenantId")]
    [InlineData(Resolved, "id")]
    public void A_public_tool_with_a_model_is_refused(string access, string parameter)
    {
        var built = Open("", access, parameter);

        Assert.Equal(["APILITE063"], ModelMcpRun.Ids(built));
        Assert.Equal(
            "Mm.Open.Run ([McpTool(\"g.open\")]): the gate attribute [McpAccess] is never asked: " + NobodyAsked,
            ModelMcpRun.Message(built, "APILITE063"));
        Assert.Equal(DiagnosticSeverity.Error, ModelMcpRun.Only(built, "APILITE063").Severity);
        Assert.DoesNotContain(McpToolGenerator.MethodName("g.open") + "(", built.Tools, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-199] a public Unscoped tool and an authenticated Bound or Resolved tool are kept")]
    [InlineData("", "McpAccessClass.Unscoped, Reason = \"open\"", "id")]
    [InlineData("[Authorize]", Bound, "tenantId")]
    [InlineData("[Authorize]", Resolved, "id")]
    public void A_public_unscoped_or_authenticated_tool_is_kept(string attributes, string access, string parameter)
    {
        var built = Open(attributes, access, parameter);

        Assert.Empty(ModelMcpRun.Ids(built));
        Assert.Contains(McpToolGenerator.MethodName("g.open") + "(", built.Tools, StringComparison.Ordinal);
    }
}
