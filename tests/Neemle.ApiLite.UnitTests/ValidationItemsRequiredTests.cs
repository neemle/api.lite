using Xunit;
using static Neemle.ApiLite.Tests.ValidationItemsTests;
using static System.StringComparison;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationItemsRequiredTests
{
    private const string Few = "V must have at least 2 items";

    [Fact(DisplayName = "[SEC][UC-025] [Required] beside a size rule refuses the null the size rule lets pass")]
    public void Required_refuses_a_null_collection_with_a_size_rule()
    {
        var (assembly, generated) = Build("""
            public sealed class Arr { [Required, MinItems(2)] public int[]? V { get; set; } }
            public sealed class Listed
            {
                [MaxItems(3), Required(ErrorMessage = "{Field} missing")] public List<int>? V { get; set; }
            }
            public class Base { [Required] public virtual IReadOnlyList<int>? V { get; set; } }
            public sealed class Split : Base { [MinItems(2)] public override IReadOnlyList<int>? V { get; set; } }
            public class Box<T> { [Required, MinItems(2)] public T V { get; set; } = default!; }
            public sealed class Closed : Box<IReadOnlyCollection<int>> { }
            """);

        Assert.Equal("V is required", Validate(assembly, "Arr", null));
        Assert.Equal(Few, Validate(assembly, "Arr", Items(1)));
        Assert.Equal("v missing", Validate(assembly, "Listed", null));
        Assert.Null(Validate(assembly, "Listed", new List<int>()));
        Assert.Equal("V is required", Validate(assembly, "Split", null));
        Assert.Equal("V is required", Validate(assembly, "Closed", null));
        Assert.Contains("if (d.V is null)", generated, Ordinal);
    }

    [Fact(DisplayName = "[UC-025] [Required] with no size rule, or on an Optional, adds no rule to a collection")]
    public void Required_alone_adds_no_rule_to_a_collection()
    {
        var alone = Generate("""public sealed class Body { [Required] public List<int>? V { get; set; } }""");
        var (assembly, _) = Build(
            """public sealed class Body { [Required, MinItems(2)] public Optional<List<int>> V { get; set; } }""");

        Assert.Empty(alone.Diagnostics);
        Assert.Empty(alone.Text("ApiLite.Validators.g.cs"));
        Assert.Null(Validate(assembly, "Body", default(Optional<List<int>>)));
    }

    [Fact(DisplayName = "[SEC][UC-025] a bad [Required] text is reported once beside a size rule, split or not")]
    public void A_bad_required_text_is_reported_once()
    {
        var together = Generate(
            """public class Body { [Required(ErrorMessage = "{No}"), MinItems(1)] public int[]? V { get; set; } }""");
        var split = Generate("""
            public class Base { [Required(ErrorMessage = "{No}")] public virtual int[]? V { get; set; } }
            public sealed class Heir : Base { [MinItems(1)] public override int[]? V { get; set; } }
            """);

        Assert.Equal("APILITE041", Assert.Single(together.Diagnostics).Id);
        Assert.Equal("APILITE041", Assert.Single(split.Diagnostics).Id);
    }

    [Fact(DisplayName = "[SEC][UC-025] a hidden collection that carries [Required] and a size rule is APILITE032 once")]
    public void A_hidden_collection_is_reported()
    {
        var outcome = Generate("""
            public class Base { [Required, MinItems(1)] public List<int>? V { get; set; } }
            public sealed class Heir : Base
            {
                [System.Text.Json.Serialization.JsonIgnore] public new int V { get; set; }
            }
            """);

        var diagnostic = Assert.Single(outcome.Diagnostics);
        Assert.Equal("APILITE032", diagnostic.Id);
        Assert.Contains("hidden by a member of the same name", diagnostic.GetMessage(), Ordinal);
    }
}
