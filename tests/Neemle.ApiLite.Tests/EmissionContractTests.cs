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

    [Theory(DisplayName = "a generator moved to the composer renders no template and its template is gone")]
    [InlineData("OpenApiGenerator.cs", "OpenApiGenerator.cs", "OpenApi.cs-template")]
    [InlineData("McpToolGenerator.cs", "McpToolEmit.cs", "McpTools.cs-template")]
    public void A_composer_generator_uses_no_template(string generator, string document, string template)
    {
        Assert.DoesNotContain("Templating", Source(generator), StringComparison.Ordinal);
        Assert.Contains("CsEmit.Document(", Source(document), StringComparison.Ordinal);
        Assert.DoesNotContain(typeof(OpenApiGenerator).Assembly.GetManifestResourceNames(),
            n => n.EndsWith(template, StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(GeneratorDir, "Templates", template)));
    }

    [Fact(DisplayName = "every generator file that renders a template or builds text is registered with its kind")]
    public void Every_text_emission_site_is_registered()
    {
        var register = Register().ToDictionary(r => r.File, r => r.Kind, StringComparer.Ordinal);
        Assert.All(register.Values, k => Assert.Contains(k, new[] { "composer", "json-text", "template" }));
        foreach (var path in Directory.GetFiles(GeneratorDir, "*.cs").Where(p => !p.Contains("Templating", StringComparison.Ordinal)))
        {
            var file = Path.GetFileName(path);
            var text = File.ReadAllText(path);
            if (text.Contains("Templating.Template", StringComparison.Ordinal))
                Assert.True(register.TryGetValue(file, out var k) && k == "template", $"{file} renders a template but is not registered as one");
            if (text.Contains("StringBuilder", StringComparison.Ordinal))
                Assert.True(register.TryGetValue(file, out var k) && k is "json-text" or "template", $"{file} builds text with a StringBuilder but is not registered");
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
                case "template":
                    Assert.Contains("Templating.Template", text, StringComparison.Ordinal);
                    break;
                case "composer":
                    Assert.DoesNotContain("Templating.Template", text, StringComparison.Ordinal);
                    Assert.Contains("Neemle.CSharpComposer", text, StringComparison.Ordinal);
                    break;
                case "json-text":
                    Assert.Contains("StringBuilder", text, StringComparison.Ordinal);
                    break;
            }
        }
    }
}
