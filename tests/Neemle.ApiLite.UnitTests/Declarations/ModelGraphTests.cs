using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ModelGraphTests
{
    private static string Model(string token, string? parent = null) =>
        "[assembly: ApiLiteModel(\"" + token + "\", typeof(Guid), typeof(HostAccess)"
        + (parent is null ? "" : ", Parent = \"" + parent + "\", ParentOf = \"OrgOfProject\"")
        + ")]\n";

    [Fact(DisplayName = "a model declared three times is reported once and none of the copies is kept")]
    public void A_model_declared_three_times_is_reported_once()
    {
        var declared = DeclarationFixture.Read(Model("orgId") + Model("orgId") + Model("orgId") + Model("other"));

        Assert.Equal(["other"], DeclarationFixture.Tokens(declared));
        Assert.Equal(
            ["APILITE054 The model 'orgId' is declared more than once with [assembly: ApiLiteModel]; every "
                + "declaration of it is dropped, so no gate is emitted from it"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a token shared by three different models is reported once and none of them is kept")]
    public void A_shared_token_is_reported_once()
    {
        var declared = DeclarationFixture.Read(
            Model("orgId") + "[assembly: ApiLiteModel(\"orgId\", typeof(int), typeof(HostAccess))]\n"
            + "[assembly: ApiLiteModel(\"orgId\", typeof(string), typeof(HostAccess))]\n" + Model("other"));

        Assert.Equal(["other"], DeclarationFixture.Tokens(declared));
        Assert.Equal(
            ["APILITE055 The model token 'orgId' is shared by two different models; every model with this token "
                + "is dropped, so declare one model per token, written as an identifier"],
            DeclarationFixture.Messages(declared));
    }

    [Theory(DisplayName = "a token that is blank or not an identifier is reported and the model is dropped")]
    [InlineData("")]
    [InlineData("two words")]
    [InlineData("class")]
    public void A_token_that_is_not_an_identifier_is_reported(string token)
    {
        var declared = DeclarationFixture.Read(Model(token) + Model("other"));

        Assert.Equal(["other"], DeclarationFixture.Tokens(declared));
        Assert.Equal(
            ["APILITE055 The model token '" + token + "' is not an identifier; every model with this token is "
                + "dropped, so declare one model per token, written as an identifier"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a null token is reported as a token that is not an identifier")]
    public void A_null_token_is_reported()
    {
        var declared = DeclarationFixture.Read(
            "[assembly: ApiLiteModel(null, typeof(Guid), typeof(HostAccess))]\n");

        Assert.Empty(declared.Models);
        var message = Assert.Single(DeclarationFixture.Messages(declared));
        Assert.StartsWith("APILITE055 The model token '' is not an identifier", message);
    }

    [Fact(DisplayName = "an unknown Parent is reported once and the model and its descendants are dropped")]
    public void An_unknown_parent_is_reported_once()
    {
        var declared = DeclarationFixture.Read(
            Model("orgId") + Model("projectId", "ghostId") + Model("jobId", "projectId")
            + Model("noteId", "projectId"));

        Assert.Equal(["orgId"], DeclarationFixture.Tokens(declared));
        Assert.Equal(
            ["APILITE057 The Parent of model 'projectId' names the model 'ghostId', which no [assembly: "
                + "ApiLiteModel] declares; the declaration is dropped"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a parent cycle of three models is reported once, and its models and children dropped")]
    public void A_parent_cycle_is_reported_once()
    {
        var declared = DeclarationFixture.Read(
            Model("keepId") + Model("aId", "cId") + Model("bId", "aId") + Model("cId", "bId") + Model("childId", "aId")
            + Model("leafId", "keepId"));

        Assert.Equal(["keepId", "leafId"], DeclarationFixture.Tokens(declared));
        Assert.Equal(
            ["APILITE058 The Parent declarations form the cycle aId -> cId -> bId -> aId, so none of these models "
                + "has a root; the models are dropped"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a model that is its own Parent is a cycle of one")]
    public void A_model_that_is_its_own_parent_is_a_cycle()
    {
        var declared = DeclarationFixture.Read(Model("orgId", "orgId"));

        Assert.Empty(declared.Models);
        Assert.Equal(
            ["APILITE058 The Parent declarations form the cycle orgId -> orgId, so none of these models has a "
                + "root; the models are dropped"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "two cycles are two reports, and chains that meet are no cycle")]
    public void Two_cycles_are_two_reports()
    {
        var declared = DeclarationFixture.Read(
            Model("rootId") + Model("leftId", "rootId") + Model("rightId", "rootId") + Model("deepId", "leftId")
            + Model("aId", "bId") + Model("bId", "aId") + Model("cId", "dId") + Model("dId", "cId"));

        Assert.Equal(["rootId", "leftId", "rightId", "deepId"], DeclarationFixture.Tokens(declared));
        Assert.Equal(
            ["APILITE058 The Parent declarations form the cycle aId -> bId -> aId, so none of these models has a "
                + "root; the models are dropped",
                "APILITE058 The Parent declarations form the cycle cId -> dId -> cId, so none of these models has a "
                + "root; the models are dropped"],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "a child of a model dropped for its shared token is dropped without a report of its own")]
    public void A_child_of_a_dropped_model_is_dropped_silently()
    {
        var declared = DeclarationFixture.Read(
            Model("orgId") + "[assembly: ApiLiteModel(\"orgId\", typeof(int), typeof(HostAccess))]\n"
            + Model("projectId", "orgId"));

        Assert.Empty(declared.Models);
        Assert.Single(DeclarationFixture.Messages(declared));
    }
}
