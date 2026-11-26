using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

public sealed class EmissionContractTests
{
    private static readonly string GeneratorDir = Path.GetDirectoryName(LibraryTree.Path("src", "Neemle.ApiLite.Generator", "Neemle.ApiLite.Generator.csproj"))!;

    private static (string File, string Kind)[] Register() =>
    [
        .. File.ReadAllLines(LibraryTree.Path("tests", "Neemle.ApiLite.Tests", "EmissionRegister.txt"))
            .Where(l => l.Length > 0)
            .Select(l => l.Split('\t'))
            .Select(c => (c[0], c[1]))
    ];

    private static string Source(string file) => File.ReadAllText(Path.Combine(GeneratorDir, file));

    [Theory(DisplayName = "a generator emits through the composer document its emitter builds")]
    [InlineData("OpenApiGenerator.cs", "OpenApiGenerator.cs")]
    [InlineData("ApiGenerator.cs", "EndpointEmit.cs")]
    [InlineData("McpToolGenerator.cs", "McpToolEmit.cs")]
    public void A_generator_emits_through_the_composer(string generator, string emitter)
    {
        Assert.Contains("Neemle.CSharpComposer", Source(generator), StringComparison.Ordinal);
        Assert.Contains("CsEmit.Document(", Source(emitter), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the generators carry no template engine, no template file and no embedded template")]
    public void No_template_is_left()
    {
        Assert.False(Directory.Exists(Path.Combine(GeneratorDir, "Templating")));
        Assert.False(Directory.Exists(Path.Combine(GeneratorDir, "Templates")));
        Assert.DoesNotContain(typeof(OpenApiGenerator).Assembly.GetManifestResourceNames(),
            n => n.EndsWith(".cs-template", StringComparison.Ordinal));
        Assert.All(Directory.GetFiles(GeneratorDir, "*.cs"),
            p => Assert.DoesNotContain("Templating", File.ReadAllText(p), StringComparison.Ordinal));
    }

    [Fact(DisplayName = "every generator file that builds text is registered with its kind")]
    public void Every_text_emission_site_is_registered()
    {
        var register = Register().ToDictionary(r => r.File, r => r.Kind, StringComparer.Ordinal);
        Assert.All(register.Values, k => Assert.Contains(k, new[] { "composer", "json-text" }));
        foreach (var path in Directory.GetFiles(GeneratorDir, "*.cs"))
        {
            var file = Path.GetFileName(path);
            if (File.ReadAllText(path).Contains("StringBuilder", StringComparison.Ordinal))
                Assert.True(register.TryGetValue(file, out var k) && k == "json-text", $"{file} builds text with a StringBuilder but is not registered");
        }
    }

    [Fact(DisplayName = "every registered file exists and still has the kind the register states")]
    public void The_register_holds_no_stale_row()
    {
        foreach (var (file, kind) in Register())
        {
            Assert.True(File.Exists(Path.Combine(GeneratorDir, file)), $"{file} is registered but does not exist");
            var text = Source(file);
            switch (kind)
            {
                case "composer":
                    Assert.Contains("Neemle.CSharpComposer", text, StringComparison.Ordinal);
                    Assert.DoesNotContain("StringBuilder", text, StringComparison.Ordinal);
                    break;
                case "json-text":
                    Assert.Contains("StringBuilder", text, StringComparison.Ordinal);
                    break;
            }
        }
    }
}
