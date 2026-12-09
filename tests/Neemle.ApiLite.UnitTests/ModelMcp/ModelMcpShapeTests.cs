using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class ModelMcpShapeTests
{
    private const string Where = "Mm.T.X ([McpTool(\"t.x\")]): ";

    private static string Tool(string attributes, string parameters, string extra = "") =>
        "[Authorize]\npublic class T\n{\n" + attributes + "\n[McpTool(\"t.x\", Description = \"d\", Mask = \"Masked\", "
        + ModelMcpRun.Tool + extra + ")]\npublic Task<Outcome<Thing>> X(" + parameters + ") => Act.Run();\n}\n";

    private static ModelMcpRun.Built Compile(string attributes, string parameters = "Guid id", string extra = "") =>
        ModelMcpRun.Compile(ModelMcpHosts.Source(Tool(attributes, parameters, extra)));

    private static string Report(string id, string attributes, string parameters = "Guid id", string extra = "") =>
        ModelMcpRun.Message(Compile(attributes, parameters, extra), id);

    [Fact(DisplayName = "APILITE023: a Resolved kind the resolvable kinds do not cover is refused by name, in "
        + "neutral words")]
    public void A_kind_that_is_not_covered_is_refused()
    {
        var message = Report("APILITE023",
            "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = \"note\", IdArg = \"id\")]");

        Assert.StartsWith(
            Where + "Resolved kind 'note' is not in ResolvableKinds (", message, StringComparison.Ordinal);
        Assert.EndsWith(
            "). Add the kind to the type the ApiLiteResolvableKinds binding names, or declare the tool unscoped with a "
            + "Reason.", message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "APILITE024: a Resolved IdArg that names no declared argument is refused with the arguments "
        + "it could name")]
    public void An_id_argument_that_is_not_declared_is_refused()
    {
        var message = Report("APILITE024",
            "[McpAccess(McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, "
            + "IdArg = \"missing\")]");

        Assert.Equal(Where + "Resolved IdArg 'missing' is not a declared argument. Declared: id.", message);
    }

    [Theory(DisplayName = "APILITE025: an Unscoped declaration with a blank Reason is refused")]
    [InlineData("")]
    [InlineData("   ")]
    public void An_unscoped_tool_needs_a_reason(string reason)
    {
        var message = Report("APILITE025", $"[McpAccess(McpAccessClass.Unscoped, Reason = \"{reason}\")]");

        Assert.Equal(Where + "an unscoped declaration needs a non-blank Reason stating why no model applies", message);
    }

    [Theory(DisplayName = "APILITE026: a declaration that carries members its class does not take, or lacks ones it "
        + "needs, is refused")]
    [InlineData(
        "McpAccessClass.Bound",
        "Bound needs Model and Arg, the declared model and the argument that carries its id")]
    [InlineData(
        "McpAccessClass.Bound, Model = \"tenantId\"",
        "Bound needs Model and Arg, the declared model and the argument that carries its id")]
    [InlineData(
        "McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\", Kind = \"parcel\"",
        "Bound carries no Kind or IdArg")]
    [InlineData(
        "McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\", IdArg = \"id\"",
        "Bound carries no Kind or IdArg")]
    [InlineData("McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\", Reason = \"x\"", "Bound carries no Reason")]
    [InlineData(
        "McpAccessClass.Resolved, Model = \"tenantId\", IdArg = \"id\"",
        "Resolved needs Model, Kind and IdArg")]
    [InlineData(
        "McpAccessClass.Resolved, Kind = ResolvableKinds.Parcel, IdArg = \"id\"",
        "Resolved needs Model, Kind and IdArg")]
    [InlineData(
        "McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel",
        "Resolved needs Model, Kind and IdArg")]
    [InlineData(
        "McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"id\", Arg = \"id\"",
        "Resolved carries no Arg")]
    [InlineData(
        "McpAccessClass.Resolved, Model = \"tenantId\", Kind = ResolvableKinds.Parcel, IdArg = \"id\", Reason = \"x\"",
        "Resolved carries no Reason")]
    [InlineData(
        "McpAccessClass.Unscoped, Reason = \"x\", Model = \"tenantId\"",
        "Unscoped carries no Model, Arg, Kind or IdArg")]
    [InlineData(
        "McpAccessClass.Unscoped, Reason = \"x\", Arg = \"id\"",
        "Unscoped carries no Model, Arg, Kind or IdArg")]
    [InlineData(
        "McpAccessClass.Unscoped, Reason = \"x\", Kind = \"parcel\"",
        "Unscoped carries no Model, Arg, Kind or IdArg")]
    [InlineData(
        "McpAccessClass.Unscoped, Reason = \"x\", IdArg = \"id\"",
        "Unscoped carries no Model, Arg, Kind or IdArg")]
    [InlineData("McpAccessClass.Unscoped, Reason = \"x\", AbsentReason = \"y\"", "Unscoped carries no AbsentReason")]
    [InlineData("(McpAccessClass)7", "the class is not Bound, Resolved or Unscoped")]
    [InlineData(
        "McpAccessClass.Bound, Model = \"nope\", Arg = \"id\"",
        "Model 'nope' is not a declared model (declared: ")]
    [InlineData(
        "McpAccessClass.Resolved, Model = \"projectId\", Kind = ResolvableKinds.Parcel, IdArg = \"id\"",
        "Resolved names model 'projectId', which declares no Resolve method to turn the id into one of its own")]
    public void A_declaration_with_the_wrong_members_is_refused(string arguments, string reason)
    {
        var message = Report("APILITE026", $"[McpAccess({arguments})]");

        Assert.StartsWith(Where + reason, message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "APILITE026: Unscoped stands alone, beside any other declaration")]
    public void Unscoped_stands_alone()
    {
        var message = Report("APILITE026",
            "[McpAccess(McpAccessClass.Unscoped, Reason = \"x\")]"
            + "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\")]");

        Assert.Equal(Where + "Unscoped stands alone: a tool that names a model is not unscoped", message);
    }

    [Fact(DisplayName = "APILITE026: an AbsentReason beside a model argument published required is refused")]
    public void An_absent_reason_beside_a_required_argument_is_refused()
    {
        var message = Report("APILITE026",
            "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\", AbsentReason = \"none\")]");

        Assert.Equal(
            Where + "AbsentReason is declared, but a model argument is published required, so every call carries an "
            + "id and there is no absent case to explain", message);
    }

    [Theory(DisplayName = "APILITE027: a Bound Arg that names no declared argument is refused with the arguments it "
        + "could name")]
    [InlineData("[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"missing\")]")]
    [InlineData(
        "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\")][McpAccess(McpAccessClass.Bound, Model "
        + "= \"scopeId\", Arg = \"missing\")]")]
    public void An_argument_that_is_not_declared_is_refused(string attributes)
    {
        var message = Report("APILITE027", attributes);

        Assert.Equal(Where + "Arg 'missing' is not a declared argument. Declared: id.", message);
    }

    [Fact(DisplayName = "APILITE028: every model argument published optional, with no AbsentReason, is refused "
        + "naming the argument")]
    public void An_optional_argument_needs_an_absent_reason()
    {
        var message = Report(
            "APILITE028", "[McpAccess(McpAccessClass.Bound, Model = \"orgId\", Arg = \"orgId\")]", "string? orgId");

        Assert.StartsWith(Where + "every model argument (orgId) is optional, so a call can carry none of them", message,
            StringComparison.Ordinal);
        Assert.EndsWith("when no such argument is carried.", message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an optional model argument that states what the action does without it is emitted")]
    public void An_absent_reason_lets_an_optional_argument_through()
    {
        var built = Compile(
            "[McpAccess(McpAccessClass.Bound, Model = \"orgId\", Arg = \"orgId\", AbsentReason = \"lists all\")]",
            "string? orgId");

        Assert.Empty(ModelMcpRun.Ids(built));
        Assert.Contains("XTool", built.Tools, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an optional argument beside a required alternative id needs no AbsentReason")]
    public void A_required_alternative_carries_the_call()
    {
        var built = Compile(
            "[McpAccess(McpAccessClass.Bound, Model = \"orgId\", Arg = \"orgId\")]"
            + "[McpAccess(McpAccessClass.Bound, Model = \"tenantId\", Arg = \"id\")]",
            "string? orgId, Guid id");

        Assert.Empty(ModelMcpRun.Ids(built));
    }
}
