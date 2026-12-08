using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class GateReadTests
{
    private const string Types = """
        public sealed class IntGateAttribute(int level) : Attribute { }

        public sealed class TwoArgGateAttribute(string first, string second) : Attribute { }

        public sealed class HiddenArgGateAttribute : Attribute
        {
            public HiddenArgGateAttribute() { }
            internal HiddenArgGateAttribute(string name) { }
        }

        public sealed class SlugGateAttribute : Attribute { }

        public static class Gates
        {
            public sealed class NestedGateAttribute : Attribute { }
        }

        public sealed class SlugAccess
        {
            public Task<bool> StringEdit(Guid caller, string id) => Task.FromResult(true);
        }
        """;

    private const string Orgs = "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(HostAccess))]\n";

    private const string Slugs = "[assembly: ApiLiteModel(\"slug\", typeof(string), typeof(SlugAccess))]\n";

    private static ModelDeclarations Read(string attributes) =>
        DeclarationFixture.Read(attributes, DeclarationFixture.Host + "\n" + Types);

    private static string Gate(string attribute, string? model, string? method) =>
        "[assembly: ApiLiteGate(typeof(" + attribute + ")"
        + (model is null ? "" : ", Model = \"" + model + "\"")
        + (method is null ? "" : ", Method = \"" + method + "\"") + ")]\n";

    [Fact(DisplayName = "gates are keyed by the metadata name of the host attribute and keep declaration order")]
    public void Gates_are_keyed_by_metadata_name()
    {
        var declared = Read(
            Orgs + Slugs + Gate("Gates.NestedGateAttribute", "orgId", "OrgReach")
            + Gate("EditGateAttribute", "orgId", "ProjectEdit")
            + Gate("NamedGateAttribute", "orgId", "ProjectEditNamed")
            + Gate("IntGateAttribute", "orgId", "ProjectEdit")
            + Gate("HiddenArgGateAttribute", "orgId", "ProjectEdit")
            + Gate("TwoArgGateAttribute", "orgId", "ProjectEdit") + Gate("SlugGateAttribute", "slug", "StringEdit"));

        Assert.Empty(declared.Problems);
        Assert.Equal(
            [new GateDeclaration("Gates+NestedGateAttribute", "orgId", "OrgReach", false),
                new GateDeclaration("EditGateAttribute", "orgId", "ProjectEdit", false),
                new GateDeclaration("NamedGateAttribute", "orgId", "ProjectEditNamed", true),
                new GateDeclaration("IntGateAttribute", "orgId", "ProjectEdit", false),
                new GateDeclaration("HiddenArgGateAttribute", "orgId", "ProjectEdit", false),
                new GateDeclaration("TwoArgGateAttribute", "orgId", "ProjectEdit", false),
                new GateDeclaration("SlugGateAttribute", "slug", "StringEdit", false)],
            declared.Gates);
    }

    [Fact(DisplayName = "a gate method is held to the shape its host attribute implies")]
    public void A_gate_method_is_held_to_the_shape_of_its_attribute()
    {
        var declared = Read(
            Orgs + Gate("NamedGateAttribute", "orgId", "ProjectEdit") + Gate("EditGateAttribute", "orgId", "Nope")
            + Gate("IntGateAttribute", "orgId", "ProjectEditNamed"));

        Assert.Empty(declared.Gates);
        Assert.Equal(
            ["APILITE056 Method of gate 'NamedGateAttribute': method 'ProjectEdit' on 'HostAccess' does not match; "
                + "the expected signature is 'Task<bool> ProjectEdit(Guid caller, Guid id, string argument)'; the "
                + "declaration of gate 'NamedGateAttribute' is dropped, so no gate is emitted from it",
                "APILITE056 Method of gate 'EditGateAttribute': method 'Nope' is not declared on 'HostAccess'; "
                + "the expected signature is 'Task<bool> Nope(Guid caller, Guid id)'; the declaration of gate "
                + "'EditGateAttribute' is dropped, so no gate is emitted from it",
                "APILITE056 Method of gate 'IntGateAttribute': method 'ProjectEditNamed' on 'HostAccess' does not "
                + "match; the expected signature is 'Task<bool> ProjectEditNamed(Guid caller, Guid id)'; the "
                + "declaration of gate 'IntGateAttribute' is dropped, so no gate is emitted from it"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a gate with no Method is reported as naming no method")]
    public void A_gate_without_a_method_is_reported()
    {
        var declared = Read(Orgs + Gate("EditGateAttribute", "orgId", null));

        Assert.Empty(declared.Gates);
        Assert.Equal(
            ["APILITE056 Method of gate 'EditGateAttribute': no method is named; the expected signature is "
                + "'Task<bool> <method>(Guid caller, Guid id)'; the declaration of gate 'EditGateAttribute' is "
                + "dropped, so no gate is emitted from it"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a gate declared three times for one attribute is reported once and none is kept")]
    public void A_gate_declared_three_times_is_reported_once()
    {
        var declared = Read(
            Orgs + Gate("EditGateAttribute", "orgId", "ProjectEdit") + Gate("EditGateAttribute", "orgId", "OrgReach")
            + Gate("EditGateAttribute", "orgId", "ProjectEdit")
            + Gate("NamedGateAttribute", "orgId", "ProjectEditNamed"));

        Assert.Equal(["NamedGateAttribute"], declared.Gates.Select(g => g.Attribute));
        Assert.Equal(
            ["APILITE054 The gate 'EditGateAttribute' is declared more than once with [assembly: ApiLiteGate]; "
                + "every declaration of it is dropped, so no gate is emitted from it"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a gate naming a model that is not declared, or none, is reported")]
    public void A_gate_naming_no_declared_model_is_reported()
    {
        var declared = Read(
            Orgs + Gate("EditGateAttribute", "ghostId", "ProjectEdit")
            + Gate("NamedGateAttribute", null, "ProjectEdit"));

        Assert.Empty(declared.Gates);
        Assert.Equal(
            ["APILITE057 The Model of gate 'EditGateAttribute' names the model 'ghostId', which no [assembly: "
                + "ApiLiteModel] declares; the declaration is dropped",
                "APILITE057 The Model of gate 'NamedGateAttribute' names the model '', which no [assembly: "
                + "ApiLiteModel] declares; the declaration is dropped"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a gate on a model that was dropped is dropped without a report of its own")]
    public void A_gate_on_a_dropped_model_is_dropped_silently()
    {
        var declared = Read(
            "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(HostAccess), Reach = \"Nope\")]\n"
            + Gate("EditGateAttribute", "orgId", "ProjectEdit"));

        Assert.Empty(declared.Gates);
        Assert.StartsWith("APILITE056 Reach of model 'orgId'", Assert.Single(DeclarationFixture.Messages(declared)));
    }

    [Fact(DisplayName = "a gate whose host attribute does not resolve is ignored")]
    public void A_gate_with_an_unresolved_attribute_is_ignored()
    {
        var declared = Read(Orgs + Gate("Missing", "orgId", "ProjectEdit"));

        Assert.Empty(declared.Gates);
        Assert.Empty(declared.Problems);
    }
}
