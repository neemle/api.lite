using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthOpenApiBodyChecksTests
{
    private const string Source = """
        namespace K
        {
            public class Named { [Required(ErrorMessage = "{Field} is needed")] public string URL { get; set; } = ""; }
            public class Plain { [Required] public string Title { get; set; } = ""; }
            public class Free { public string Title { get; set; } = ""; }
        }
        """;

    private static (BodyChecks Checks, Microsoft.CodeAnalysis.Compilation Compilation) Make(bool wire = true)
    {
        var compilation = GeneratorCompileHarness.Compile(
            "Checks_" + Guid.NewGuid().ToString("N"), AuthOpenApiRuntime.Usings + Source,
            GeneratorCompileHarness.PlatformReferences(), nullable: false);
        var settings = wire ? OpenApiWireSettings.From(BuildProperties.None.GlobalOptions) : null;
        return (new BodyChecks(compilation.Assembly, settings), compilation);
    }

    [Theory(DisplayName = "[UC-030] [APIL-131 F17] a body type is read once for the controller however many actions "
                          + "take it, and the answer is the validator and the REST validator of the type")]
    [InlineData("K.Named", true, true)]
    [InlineData("K.Plain", true, false)]
    [InlineData("K.Free", false, false)]
    public void A_type_is_read_once(string name, bool validate, bool rest)
    {
        var (checks, compilation) = Make();
        var type = compilation.GetTypeByMetadataName(name)!;

        var first = checks.Of(type);
        var second = checks.Of(type);
        var third = checks.Of(type);

        Assert.Equal((validate, rest), first);
        Assert.Equal(first, second);
        Assert.Equal(first, third);
        Assert.Equal(1, checks.Reads);
    }

    [Fact(DisplayName = "[UC-030] [APIL-131 F17] each type is read once, and a controller read without codec settings "
                        + "has no REST validator")]
    public void Each_type_is_read_once_and_no_settings_means_no_rest_validator()
    {
        var (checks, compilation) = Make();
        var (bare, other) = Make(false);
        var named = compilation.GetTypeByMetadataName("K.Named")!;

        checks.Of(named);
        checks.Of(compilation.GetTypeByMetadataName("K.Plain")!);
        checks.Of(named);

        Assert.Equal(2, checks.Reads);
        Assert.Equal((true, false), bare.Of(other.GetTypeByMetadataName("K.Named")!));
    }
}
