using System.Reflection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

// Which options of its options file the pre-compile runner hands to the generators (APIL-58). The compiler's run reads
// every ApiLite* and JsonLite* build property except the stand-down key ApiLitePreCompile, which the runner never
// receives: it never stands itself down. The runner assembly is not referenced by this project, so it is loaded the
// way GeneratorRegistryTests loads it, from the build output of the stage that has just built the solution, and
// Execute is the one public entry the runner has.
[Trait("Layer", "Unit")]
public sealed class RunnerOptionsTests
{
    private const string Header = """
        using System;

        """;

    // Cfg is a codec root only because the build property JsonLiteRootAttributes names RootAttribute; its member Hidden
    // is skipped only because JsonLiteIgnoreAttributes names HideAttribute. Without either property the output has no
    // codec for Cfg, and with only the first it has one that writes Hidden.
    private const string Cfg = """
        namespace Wire
        {
            [Root]
            public sealed partial class Cfg
            {
                public int A { get; set; }
                [Hide] public int Hidden { get; set; }
            }
        }
        """;

    private static readonly string[] EmitterOptions =
    [
        "JsonLiteRootAttributes=Wire.RootAttribute",
        "JsonLiteIgnoreAttributes=Wire.HideAttribute",
    ];

    private static Assembly RunnerAssembly()
    {
        var found = new List<string>();
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var runner = Path.Combine(dir.FullName, "src", "Neemle.ApiLite.Runner", "bin");
            if (!Directory.Exists(runner)) continue;
            found.AddRange(Directory.GetFiles(runner, "Neemle.ApiLite.Runner.dll", SearchOption.AllDirectories));
            break;
        }
        var release = AppContext.BaseDirectory.Contains("Release", StringComparison.Ordinal);
        var configuration = release ? "Release" : "Debug";
        var path = Assert.Single(found, f => f.Contains(configuration, StringComparison.Ordinal));
        return Assembly.LoadFrom(path);
    }

    private static Type Runner() => RunnerAssembly().GetType("Neemle.ApiLite.Runner.Runner")!;

    private static IReadOnlyList<ISourceGenerator> DefaultGenerators() =>
        (IReadOnlyList<ISourceGenerator>)Runner().GetMethod("DefaultGenerators")!.Invoke(null, null)!;

    private sealed record Ran(int Exit, string Log, Dictionary<string, string> Files);

    // One run of Runner.Execute over one source text and an options file, in a folder of its own; the files it wrote
    // are returned by path below the out folder.
    private static Ran Execute(string source, string[] options, IReadOnlyList<ISourceGenerator> generators)
    {
        var work = Path.Combine(Path.GetTempPath(), "apilite-runner-options-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var path = Path.Combine(work, "Rows.cs");
            File.WriteAllText(path, source);
            File.WriteAllText(Path.Combine(work, "sources.txt"), path + "\n");
            var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
            File.WriteAllText(Path.Combine(work, "refs.txt"), string.Join("\n", platform) + "\n");
            File.WriteAllText(Path.Combine(work, "options.txt"), string.Join("\n", options) + "\n");
            var output = new StringWriter();
            var exit = (int)Runner().GetMethod("Execute")!.Invoke(null,
            [
                new[]
                {
                    Path.Combine(work, "out"), Path.Combine(work, "sources.txt"), Path.Combine(work, "refs.txt"),
                    "@" + Path.Combine(work, "options.txt"),
                },
                generators,
                output,
            ])!;
            var files = Directory.Exists(Path.Combine(work, "out"))
                ? Directory.GetFiles(Path.Combine(work, "out"), "*", SearchOption.AllDirectories)
                    .ToDictionary(f => Path.GetRelativePath(Path.Combine(work, "out"), f), File.ReadAllText)
                : new Dictionary<string, string>();
            return new Ran(exit, output.ToString(), files);
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    // A generator that reports which of the named build properties it can read, as a comment of one generated file.
    private sealed class KeyProbe(string[] names) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context) =>
            context.RegisterSourceOutput(context.AnalyzerConfigOptionsProvider, (spc, options) =>
            {
                var seen = names.Where(n => options.GlobalOptions.TryGetValue("build_property." + n, out _));
                spc.AddSource("Seen.g.cs", "// seen=" + string.Join(",", seen.Order(StringComparer.Ordinal)) + "\n");
            });
    }

    private static readonly string[] Named =
    [
        "ApiLiteTenantRouteToken", "ApiLitePreCompile", "ApiLiteRunnerProbe", "JsonLiteRootAttributes",
        "JsonLiteNaming",
        "XApiLiteTenantRouteToken", "XJsonLiteNaming", "Nullable", "AssemblyName", "Other",
    ];

    private static string Seen(Ran ran) =>
        Assert.Single(ran.Files, f => f.Key.EndsWith("Seen.g.cs", StringComparison.Ordinal)).Value.Trim();

    [Fact(DisplayName = "an ApiLite* key and a JsonLite* key reach the generators; the stand-down key, the probe key "
                        + "and any other key do not")]
    public void The_filter_keeps_the_two_prefixes_and_drops_the_stand_down_key()
    {
        var ran = Execute(
            "public class P { }\n",
            [
                "ApiLiteTenantRouteToken=town", "ApiLitePreCompile=true", "ApiLiteRunnerProbe=/probe",
                "JsonLiteRootAttributes=Wire.RootAttribute", "JsonLiteNaming=snake",
                "XApiLiteTenantRouteToken=a", "XJsonLiteNaming=b", "Nullable=enable", "AssemblyName=Rows", "Other=1",
            ],
            [new KeyProbe(Named).AsSourceGenerator()]);

        Assert.Equal(0, ran.Exit);
        Assert.Equal("// seen=ApiLiteTenantRouteToken,JsonLiteNaming,JsonLiteRootAttributes", Seen(ran));
    }

    [Fact(DisplayName = "an options file that names ApiLitePreCompile changes no byte the runner writes")]
    public void The_stand_down_key_changes_no_output()
    {
        var source = Header + PeerAddedMemberAnalyzerTests.Attributes + Cfg;

        var plain = Execute(source, EmitterOptions, DefaultGenerators());
        var named = Execute(source, [.. EmitterOptions, "ApiLitePreCompile=true"], DefaultGenerators());

        Assert.Equal(0, plain.Exit);
        Assert.Equal(0, named.Exit);
        Assert.Contains(plain.Files.Keys, k => k.EndsWith("ApiLite.JsonCodecs.g.cs", StringComparison.Ordinal));
        Assert.Contains(plain.Files.Keys, k => k.EndsWith("ApiLite.SeenMembers.g.cs", StringComparison.Ordinal));
        Assert.Equal(plain.Files.OrderBy(f => f.Key, StringComparer.Ordinal),
            named.Files.OrderBy(f => f.Key, StringComparer.Ordinal));
    }

    private const string Service = """
        using System;
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace Wire
        {
            [ApiController("rows")]
            public sealed class RowsController
            {
                [Post("go")]
                public Task<Outcome<int>> Go(Body body) => throw new NotImplementedException();
            }

            public sealed class Body { public string? Name { get; set; } }
        }
        """;

    [Fact(DisplayName = "with nothing configured the runner writes, file for file, what the driver generates")]
    public void Default_options_give_the_driver_output()
    {
        var ran = Execute(Service, ["Nullable=enable", "AssemblyName=Rows"], DefaultGenerators());
        Assert.Equal(0, ran.Exit);

        var compilation = GeneratorCompileHarness.Compile(
            "Rows", Service, GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        var driven = GeneratorCompileHarness.Run(
            compilation, BuildProperties.None,
            [.. DefaultGenerators().Select(g => g.GetGeneratorType()).Select(t => (IIncrementalGenerator)
                Activator.CreateInstance(t)!)]);
        var expected = driven.Result.Results
            .SelectMany(r => r.GeneratedSources.Select(s => (
                Key: r.Generator.GetGeneratorType().FullName + "/" + s.HintName, Text: s.SourceText.ToString())))
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .ToArray();

        Assert.True(expected.Length >= 3, string.Join(", ", expected.Select(e => e.Key)));
        Assert.Equal(
            expected,
            ran.Files.Select(f => (Key: f.Key.Replace('\\', '/'), Text: f.Value))
                .OrderBy(e => e.Key, StringComparer.Ordinal).ToArray());
    }

    private static string Of(Dictionary<string, string> files, string suffix) =>
        Assert.Single(files, f => f.Key.EndsWith(suffix, StringComparison.Ordinal)).Value;

    [Fact(DisplayName = "with JsonLiteRootAttributes and JsonLiteIgnoreAttributes the runner writes the same codecs "
                        + "and manifest as the generator driver given the same options")]
    public void The_runner_and_the_compiler_run_agree_on_the_emitter_properties()
    {
        var source = Header + PeerAddedMemberAnalyzerTests.Attributes + Cfg;
        var ran = Execute(source, ["Nullable=enable", "AssemblyName=Rows", .. EmitterOptions], DefaultGenerators());
        Assert.Equal(0, ran.Exit);

        var compilation = GeneratorCompileHarness.Compile(
            "Rows", source, GeneratorCompileHarness.PlatformReferences(), uniqueName: false);
        var driven = GeneratorCompileHarness.Run(
            compilation,
            new BuildProperties(EmitterOptions.Select(o => o.Split('=', 2))
                .ToDictionary(p => "build_property." + p[0], p => p[1])),
            new JsonCodecGenerator(), new SeenMembersGenerator());

        var codecs = driven.Text("ApiLite.JsonCodecs.g.cs");
        var manifest = driven.Text("ApiLite.SeenMembers.g.cs");
        // The properties did something: a codec for the configured root without its ignored member, and its manifest.
        Assert.Contains("Cfg", codecs);
        Assert.DoesNotContain("Hidden", codecs, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Wire.Cfg", manifest);
        Assert.Contains("Wire.HideAttribute", manifest);

        Assert.Equal(codecs, Of(ran.Files, "ApiLite.JsonCodecs.g.cs"));
        Assert.Equal(manifest, Of(ran.Files, "ApiLite.SeenMembers.g.cs"));
    }

    // Reviewer-authored tests, placed unchanged apart from their place in this file (origin: APIL-58, FULL, round 1).
    [Trait("Layer", "Unit")]
    public sealed class RunnerCanonicalOverrideTests
    {
        [Theory]
        [InlineData("JsonLiteRootattributes")]
        [InlineData("jsonliteRootAttributes")]
        public void Canonical_override_remains_readable(string firstSpelling)
        {
            var probe = new Capture();
            var result = typeof(RunnerOptionsTests)
                .GetMethod("Execute", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null,
                [
                    "public class P {}",
                    new[]
                    {
                        firstSpelling + "=old",
                        "JsonLiteRootAttributes=Wire.RootAttribute",
                    },
                    new[] { probe.AsSourceGenerator() },
                ])!;

            Assert.Equal(0, (int)result.GetType().GetProperty("Exit")!.GetValue(result)!);
            Assert.True(probe.Executed);
            Assert.Equal("Wire.RootAttribute", probe.Value);
        }

        private sealed class Capture : IIncrementalGenerator
        {
            public bool Executed;
            public string? Value;

            public void Initialize(IncrementalGeneratorInitializationContext context) =>
                context.RegisterSourceOutput(context.AnalyzerConfigOptionsProvider, (_, p) =>
                {
                    Executed = true;
                    Value = p.GlobalOptions.TryGetValue(
                        "build_property.JsonLiteRootAttributes", out var value)
                        ? value : null;
                });
        }
    }

    [Trait("Layer", "Unit")]
    public sealed class RunnerProbeAliasTests
    {
        [Fact]
        public void Probe_option_is_excluded_after_a_case_collision()
        {
            var probe = new Capture();
            var result = typeof(RunnerOptionsTests)
                .GetMethod("Execute", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null,
                [
                    "public class P {}",
                    new[]
                    {
                        "ApiLiteRunnerprobe=/old",
                        "ApiLiteRunnerProbe=/new",
                    },
                    new[] { probe.AsSourceGenerator() },
                ])!;

            Assert.Equal(0, (int)result.GetType().GetProperty("Exit")!.GetValue(result)!);
            Assert.True(probe.Executed);
            Assert.Null(probe.Value);
        }

        private sealed class Capture : IIncrementalGenerator
        {
            public bool Executed;
            public string? Value;

            public void Initialize(IncrementalGeneratorInitializationContext context) =>
                context.RegisterSourceOutput(context.AnalyzerConfigOptionsProvider, (_, p) =>
                {
                    Executed = true;
                    Value = p.GlobalOptions.TryGetValue(
                        "build_property.ApiLiteRunnerprobe", out var value)
                        ? value : null;
                });
        }
    }

    // Reviewer-authored test, placed unchanged apart from its place in this file (origin: APIL-58, FULL, round 2).
    [Trait("Layer", "Unit")]
    public sealed class RunnerStandDownAliasTests
    {
        [Fact]
        public void Stand_down_case_alias_is_not_forwarded()
        {
            var probe = new Capture();
            var result = typeof(RunnerOptionsTests)
                .GetMethod("Execute", BindingFlags.Static | BindingFlags.NonPublic)!
                .Invoke(null,
                [
                    "public class P {}",
                    new[] { "ApiLitePrecompile=true" },
                    new[] { probe.AsSourceGenerator() },
                ])!;

            Assert.Equal(0, (int)result.GetType()
                .GetProperty("Exit")!.GetValue(result)!);
            Assert.True(probe.Executed);
            Assert.False(probe.Forwarded);
        }

        private sealed class Capture : IIncrementalGenerator
        {
            public bool Executed;
            public bool Forwarded;

            public void Initialize(IncrementalGeneratorInitializationContext context) =>
                context.RegisterSourceOutput(
                    context.AnalyzerConfigOptionsProvider, (spc, provider) =>
                    {
                        Executed = true;
                        Forwarded = provider.GlobalOptions.TryGetValue(
                            "build_property.ApiLitePrecompile", out _);
                    });
        }
    }
}
