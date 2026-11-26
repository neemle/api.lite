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

    [Fact(DisplayName = "the OpenAPI generator emits through the composer and its template is gone")]
    public void The_openapi_generator_uses_no_template()
    {
        Assert.DoesNotContain("Templating", Source("OpenApiGenerator.cs"), StringComparison.Ordinal);
        Assert.Contains("CsEmit.Document(", Source("OpenApiGenerator.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain(typeof(OpenApiGenerator).Assembly.GetManifestResourceNames(),
            n => n.EndsWith("OpenApi.cs-template", StringComparison.Ordinal));
        Assert.False(File.Exists(Path.Combine(GeneratorDir, "Templates", "OpenApi.cs-template")));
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
