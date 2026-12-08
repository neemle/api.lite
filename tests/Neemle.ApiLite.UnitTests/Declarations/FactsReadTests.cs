using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class FactsReadTests
{
    private const string Types = """
        public class MemberBase { public Guid? OrgId { get; set; } }
        public sealed class InheritedFacts : MemberBase { public static InheritedFacts Of(HttpContext c) => new(); }
        public sealed class PropertyFacts
        {
            public Guid? OrgId { get; set; }
            public string? Slug { get; set; }
            public static PropertyFacts Of(HttpContext c) => new();
        }
        public sealed class FieldFacts
        {
            public Guid? OrgId;
            public static FieldFacts Of(HttpContext c) => new();
        }
        public sealed class NoOfFacts { public Guid? OrgId { get; set; } }
        public sealed class InstanceOfFacts
        {
            public Guid? OrgId { get; set; }
            public InstanceOfFacts Of(HttpContext c) => this;
        }
        public sealed class StringArgFacts
        {
            public Guid? OrgId { get; set; }
            public static StringArgFacts Of(string c) => new();
        }
        public sealed class ArrayArgFacts
        {
            public Guid? OrgId { get; set; }
            public static ArrayArgFacts Of(int[] c) => new();
        }
        public sealed class TwoArgFacts
        {
            public Guid? OrgId { get; set; }
            public static TwoArgFacts Of(HttpContext c, int more) => new();
        }
        public sealed class WrongReturnFacts
        {
            public Guid? OrgId { get; set; }
            public static object Of(HttpContext c) => new();
        }
        public sealed class HiddenOfFacts
        {
            public Guid? OrgId { get; set; }
            private static HiddenOfFacts Of(HttpContext c) => new();
        }
        public sealed class ReadonlyFacts
        {
            public readonly Guid? OrgId = null;
            public static ReadonlyFacts Of(HttpContext c) => new();
        }
        public sealed class InitFacts
        {
            public Guid? OrgId { get; init; }
            public static InitFacts Of(HttpContext c) => new();
        }
        public sealed class GetOnlyFacts
        {
            public Guid? OrgId { get; }
            public static GetOnlyFacts Of(HttpContext c) => new();
        }
        public sealed class StaticMemberFacts
        {
            public static Guid? OrgId { get; set; }
            public static StaticMemberFacts Of(HttpContext c) => new();
        }
        public sealed class StaticFieldFacts
        {
            public static Guid? OrgId;
            public static StaticFieldFacts Of(HttpContext c) => new();
        }
        public sealed class WrongTypeFacts
        {
            public Guid OrgId { get; set; }
            public static WrongTypeFacts Of(HttpContext c) => new();
        }
        public sealed class WrongFieldTypeFacts
        {
            public Guid OrgId;
            public static WrongFieldTypeFacts Of(HttpContext c) => new();
        }
        public sealed class PrivateSetFacts
        {
            public Guid? OrgId { get; private set; }
            public static PrivateSetFacts Of(HttpContext c) => new();
        }
        public sealed class PrivateFieldFacts
        {
            private Guid? OrgId;
            public static PrivateFieldFacts Of(HttpContext c) => new();
        }
        public sealed class MethodNamedFacts
        {
            public Guid? OrgId() => null;
            public static MethodNamedFacts Of(HttpContext c) => new();
        }
        public sealed class BareFacts { public static BareFacts Of(HttpContext c) => new(); }
        public sealed class SlugAccess { }
        """;

    private const string Orgs = "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(HostAccess))]\n";

    private const string Slugs = "[assembly: ApiLiteModel(\"slug\", typeof(string), typeof(SlugAccess))]\n";

    private static ModelDeclarations Read(string models, string facts) =>
        DeclarationFixture.Read(
            models + "[assembly: ApiLiteFacts(" + (facts == "null" ? facts : "typeof(" + facts + ")") + ")]\n",
            DeclarationFixture.Host + "\n" + Types);

    private static string Of(string facts) =>
        "APILITE059 The facts type '" + facts + "' has no accessible static Of(HttpContext) that returns the facts "
        + "type; the facts declaration is dropped, so no request facts are stamped";

    private static string Member(string facts, string member, string type, string model) =>
        "APILITE059 The facts type '" + facts + "' has no settable member '" + member + "' of type '" + type
        + "' for the model '" + model + "'; the facts declaration is dropped, so no request facts are stamped";

    [Theory(DisplayName = "a facts type with the static Of and a settable nullable member per model is accepted")]
    [InlineData("PropertyFacts")]
    [InlineData("FieldFacts")]
    [InlineData("InheritedFacts")]
    public void A_facts_type_that_fits_is_accepted(string facts)
    {
        var declared = Read(Orgs, facts);

        Assert.Equal(new FactsDeclaration("global::" + facts), declared.Facts);
        Assert.Empty(declared.Problems);
    }

    [Fact(DisplayName = "a reference id keeps its own type in the facts member")]
    public void A_reference_id_keeps_its_type()
    {
        var declared = Read(Orgs + Slugs, "PropertyFacts");

        Assert.Equal(new FactsDeclaration("global::PropertyFacts"), declared.Facts);
        Assert.Empty(declared.Problems);
    }

    [Theory(DisplayName = "a facts type without an accessible static Of(HttpContext) of its own type is reported")]
    [InlineData("NoOfFacts")]
    [InlineData("InstanceOfFacts")]
    [InlineData("StringArgFacts")]
    [InlineData("ArrayArgFacts")]
    [InlineData("TwoArgFacts")]
    [InlineData("WrongReturnFacts")]
    [InlineData("HiddenOfFacts")]
    public void A_facts_type_without_of_is_reported(string facts)
    {
        var declared = Read(Orgs, facts);

        Assert.Null(declared.Facts);
        Assert.Equal([Of(facts)], DeclarationFixture.Messages(declared));
    }

    [Theory(DisplayName = "a facts type without a settable member of the nullable id type is reported")]
    [InlineData("ReadonlyFacts")]
    [InlineData("InitFacts")]
    [InlineData("GetOnlyFacts")]
    [InlineData("StaticMemberFacts")]
    [InlineData("StaticFieldFacts")]
    [InlineData("WrongTypeFacts")]
    [InlineData("WrongFieldTypeFacts")]
    [InlineData("PrivateSetFacts")]
    [InlineData("PrivateFieldFacts")]
    [InlineData("MethodNamedFacts")]
    [InlineData("BareFacts")]
    public void A_facts_type_without_the_member_is_reported(string facts)
    {
        var declared = Read(Orgs, facts);

        Assert.Null(declared.Facts);
        Assert.Equal([Member(facts, "OrgId", "Guid?", "orgId")], DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "every missing part is its own report, in the order of Of and then the models")]
    public void Every_missing_part_is_its_own_report()
    {
        var declared = Read(Orgs + Slugs, "NoOfFacts");

        Assert.Equal(
            [Of("NoOfFacts"), Member("NoOfFacts", "Slug", "string", "slug")],
            DeclarationFixture.Messages(declared));
    }

    [Fact(DisplayName = "with no model declared only the static Of is required, and a dropped model needs no member")]
    public void Without_models_only_of_is_required()
    {
        var plain = Read("", "BareFacts");
        var dropped = Read(
            "[assembly: ApiLiteModel(\"orgId\", typeof(Guid), typeof(HostAccess), Reach = \"Nope\")]\n", "BareFacts");
        var missing = Read("", "NoOfFacts");

        Assert.Equal(new FactsDeclaration("global::BareFacts"), plain.Facts);
        Assert.Empty(plain.Problems);
        Assert.Equal(new FactsDeclaration("global::BareFacts"), dropped.Facts);
        Assert.Equal([Of("NoOfFacts")], DeclarationFixture.Messages(missing));
    }

    [Theory(DisplayName = "a facts declaration whose type does not resolve, or is null, is ignored")]
    [InlineData("Missing")]
    [InlineData("null")]
    public void A_facts_declaration_with_an_unresolved_type_is_ignored(string facts)
    {
        var declared = Read(Orgs, facts);

        Assert.Null(declared.Facts);
        Assert.Empty(declared.Problems);
    }
}
