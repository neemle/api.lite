using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Neemle.ApiLite.Runner;

public static class Program
{
    public const string ProbeEnvironment = "APILITE_RUNNER_PROBE";

    public static int Main(string[] args)
    {
        var probes = Bootstrap.ProbeDirectories(args, Environment.GetEnvironmentVariable(ProbeEnvironment));
        Bootstrap.Install(probes);
        try
        {
            return Run(args);
        }
        catch (Exception error) when (Bootstrap.IsUnresolved(error, out var assembly))
        {
            Console.WriteLine(Bootstrap.Unresolved(assembly, probes));
            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Run(string[] args)
    {
        if (args.Contains("--self-test")) return SelfTest.Run();
        return Runner.Execute(args, Runner.DefaultGenerators(), Console.Out);
    }
}

public static class Runner
{
    static readonly (System.Text.RegularExpressions.Regex Marker, string Label, string Generator)[] Markers =
    {
        (new(@"[\[,]\s*(?:Neemle\s*\.\s*ApiLite\s*\.\s*)?ApiController(?:Attribute)?\b"), "ApiController", "Neemle.ApiLite.Generator.ApiGenerator"),
        (new(@"[\[,]\s*(?:Neemle\s*\.\s*ApiLite\s*\.\s*)?McpToolHost(?:Attribute)?\b"), "McpToolHost", "Neemle.ApiLite.Generator.McpToolGenerator"),
    };

    public static IReadOnlyList<ISourceGenerator> DefaultGenerators() => new ISourceGenerator[]
    {
        new Neemle.ApiLite.Generator.ApiGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.McpToolGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.OpenApiGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.ValidationGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.RegistrationGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.JsonCodecGenerator().AsSourceGenerator(),
        new Neemle.ApiLite.Generator.SeenMembersGenerator().AsSourceGenerator(),
    };

    public static int Execute(string[] args, IReadOnlyList<ISourceGenerator> generators, TextWriter output)
    {
        if (args.Length < 3)
        {
            output.WriteLine("ApiLiteRunner : error PRECOMPILE000: usage: Neemle.ApiLite.Runner <outDir> <sources.txt> <refs.txt> [Key=Value ...]");
            return 2;
        }

        var outDir = Path.GetFullPath(args[0]);
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // The build properties keep each key as written: a generator reads a property by its exact name, so a key that
        // an earlier spelling of the same name would absorb stays a property of its own.
        var buildProperties = new Dictionary<string, string>(StringComparer.Ordinal);
        string? peerList = null;
        foreach (var arg in args.Skip(3))
        {
            if (arg.StartsWith("peers:", StringComparison.Ordinal)) { peerList = arg["peers:".Length..]; continue; }
            var pairs = arg.StartsWith('@') && File.Exists(arg[1..]) ? File.ReadAllLines(arg[1..]) : new[] { arg };
            foreach (var pair in pairs)
            {
                var cut = pair.IndexOf('=');
                if (cut <= 0) continue;
                options[pair[..cut]] = pair[(cut + 1)..];
                if (GlobalOptionsProvider.Forwards(pair[..cut])) buildProperties[pair[..cut]] = pair[(cut + 1)..];
            }
        }

        var parse = ParseOptions(options);
        var sourceTexts = new List<string>();
        var trees = new List<SyntaxTree>();
        foreach (var path in File.ReadAllLines(args[1]).Where(l => l.Length > 0))
        {
            if (!File.Exists(path))
            {
                output.WriteLine($"ApiLiteRunner : error PRECOMPILE003: the compile item '{path}' does not exist.");
                return 1;
            }
            var text = File.ReadAllText(path);
            sourceTexts.Add(text);
            var tree = CSharpSyntaxTree.ParseText(text, parse, path);
            var syntaxError = tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
            if (syntaxError is not null)
            {
                output.WriteLine($"ApiLiteRunner : error PRECOMPILE005: the compile item '{path}' does not parse ({Format(syntaxError)}); generating from a partial tree would emit a different output than the compiler's own run.");
                return 1;
            }
            trees.Add(tree);
        }

        var references = new List<MetadataReference>();
        foreach (var path in File.ReadAllLines(args[2]).Where(l => l.Length > 0).Distinct(StringComparer.Ordinal))
        {
            if (!File.Exists(path))
            {
                output.WriteLine($"ApiLiteRunner : error PRECOMPILE004: the reference '{path}' does not exist.");
                return 1;
            }
            references.Add(MetadataReference.CreateFromFile(path));
        }

        var compilation = CSharpCompilation.Create(
            options.GetValueOrDefault("AssemblyName") is { Length: > 0 } name ? name : "ApiLitePreCompile",
            trees, references, CompilationOptions(options));

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var driver = CSharpGeneratorDriver.Create(generators, additionalTexts: null, parseOptions: parse, optionsProvider: new GlobalOptionsProvider(buildProperties));
        GeneratorDriverRunResult Api(CSharpCompilation c)
        {
            driver = (CSharpGeneratorDriver)driver.RunGenerators(c);
            return driver.GetRunResult();
        }
        static string Texts(GeneratorDriverRunResult r) => string.Join("\u0001", r.Results.SelectMany(x => x.GeneratedSources).Select(x => x.HintName + x.SourceText));
        static string Of(List<(string Path, string Text)> files) => string.Join("\u0001", files.Select(f => f.Path + f.Text));
        var peers = peerList is null ? null : PeerPass.Read(peerList, parse, output);
        GeneratorDriverRunResult result;
        if (peers is null) result = Api(compilation);
        else
        {
            var load = clock.ElapsedMilliseconds;
            var added = peers.Run(compilation);
            var first = clock.ElapsedMilliseconds;
            result = Api(peers.With(compilation, added));
            var api = clock.ElapsedMilliseconds;
            output.WriteLine($"ApiLiteRunner : PHASES load={load} peers1={first - load} apilite={api - first}");
            var stable = false;
            var passes = 1;
            for (; passes <= 3 && !stable; passes++)
            {
                // What the compiler will show the other generators: the sources and ApiLite's files.
                var apiFiles = result.Results.SelectMany(x => x.GeneratedSources.Select(g =>
                    ($"/apilite/{x.Generator.GetGeneratorType().FullName}/{g.HintName}", g.SourceText.ToString()))).ToList();
                var next = peers.Run(peers.With(compilation, apiFiles));
                if (Of(next) == Of(added)) { stable = true; continue; }
                var again = Api(peers.With(compilation, next));
                stable = Texts(again) == Texts(result);
                added = next;
                result = again;
            }
            output.WriteLine($"ApiLiteRunner : PEERS files={added.Count} passes={passes} stable={stable} ms={clock.ElapsedMilliseconds}");
            if (!stable)
            {
                output.WriteLine("ApiLiteRunner : warning PRECOMPILE012: another generator's output and ApiLite's depend on each other and do not settle; ApiLite ignores the other generators' output.");
                result = Api(compilation);
            }
        }
        if (peers is not null) output.WriteLine($"ApiLiteRunner : GENERATE ms={clock.ElapsedMilliseconds} compiler={typeof(CSharpCompilation).Assembly.GetName().Version}");

        var failed = false;
        var emitted = new List<(string Dir, string Hint, SourceText Text)>();
        foreach (var run in result.Results)
        {
            var type = run.Generator.GetGeneratorType().FullName!;
            if (run.Exception is not null)
            {
                failed = true;
                output.WriteLine($"ApiLiteRunner : error PRECOMPILE001: generator {type} threw {run.Exception.GetType().Name}: {FirstLine(run.Exception.Message)}");
                output.WriteLine(run.Exception.ToString());
            }
            foreach (var d in run.Diagnostics)
            {
                if (d.Severity is DiagnosticSeverity.Hidden or DiagnosticSeverity.Info) continue;
                if (d.Severity == DiagnosticSeverity.Error) failed = true;
                output.WriteLine(Format(d));
            }
            foreach (var s in run.GeneratedSources) emitted.Add((type, s.HintName, s.SourceText));
        }

        foreach (var (marker, label, generatorType) in Markers)
        {
            if (failed || !result.Results.Any(r => r.Generator.GetGeneratorType().FullName == generatorType)) continue;
            if (!sourceTexts.Any(t => marker.IsMatch(t)) || emitted.Any(e => e.Dir == generatorType)) continue;
            failed = true;
            output.WriteLine($"ApiLiteRunner : error PRECOMPILE002: generator {generatorType} emitted no file although the sources declare a [{label}] type; a reference it needs is probably missing from refs.txt.");
        }
        if (failed) return 1;

        WriteTree(outDir, emitted);
        output.WriteLine($"ApiLiteRunner : {emitted.Count} generated file(s) in {outDir}");
        return 0;
    }

    static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    static string Format(Diagnostic d)
    {
        var severity = d.Severity == DiagnosticSeverity.Error ? "error" : "warning";
        return $"{Origin(d.Location)}: {severity} {d.Id}: {d.GetMessage()}";
    }

    // The canonical MSBuild origin, path(line,column) with 1-based positions of the start of the span: the Exec task
    // that runs this program reads a line in that form as a build warning or error, whatever the importance of its
    // standard output. GetLineSpan().ToString() writes "path: (l,c)-(l,c)", which no reader of canonical lines
    // recognises.
    static string Origin(Location location)
    {
        if (location == Location.None) return "ApiLiteRunner ";
        var span = location.GetLineSpan();
        var start = span.StartLinePosition;
        return $"{span.Path}({start.Line + 1},{start.Character + 1})";
    }

    static bool IsTrue(Dictionary<string, string> o, string key) =>
        o.TryGetValue(key, out var v) && v.Equals("true", StringComparison.OrdinalIgnoreCase);

    static CSharpParseOptions ParseOptions(Dictionary<string, string> o)
    {
        var language = LanguageVersion.Latest;
        if (o.TryGetValue("LangVersion", out var lang) && lang.Length > 0
            && !LanguageVersionFacts.TryParse(lang, out language))
            language = LanguageVersion.Latest;
        var symbols = (o.GetValueOrDefault("DefineConstants") ?? "")
            .Split(new[] { ';', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        var documentation = IsTrue(o, "GenerateDocumentationFile") ? DocumentationMode.Diagnose : DocumentationMode.None;
        var interceptors = o.GetValueOrDefault("InterceptorsNamespaces") ?? "";
        var parse = new CSharpParseOptions(language, documentation, SourceCodeKind.Regular, symbols);
        return interceptors.Length == 0 ? parse : parse.WithFeatures([new("InterceptorsNamespaces", interceptors), new("InterceptorsPreviewNamespaces", interceptors)]);
    }

    static CSharpCompilationOptions CompilationOptions(Dictionary<string, string> o)
    {
        var kind = (o.GetValueOrDefault("OutputType") ?? "Library") switch
        {
            "Exe" => OutputKind.ConsoleApplication,
            "WinExe" => OutputKind.WindowsApplication,
            _ => OutputKind.DynamicallyLinkedLibrary,
        };
        var nullable = (o.GetValueOrDefault("Nullable") ?? "").ToLowerInvariant() switch
        {
            "enable" => NullableContextOptions.Enable,
            "warnings" => NullableContextOptions.Warnings,
            "annotations" => NullableContextOptions.Annotations,
            _ => NullableContextOptions.Disable,
        };
        return new CSharpCompilationOptions(kind, nullableContextOptions: nullable, allowUnsafe: IsTrue(o, "AllowUnsafeBlocks"));
    }

    static void WriteTree(string outDir, List<(string Dir, string Hint, SourceText Text)> emitted)
    {
        Directory.CreateDirectory(outDir);
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (dir, hint, text) in emitted)
        {
            var path = Path.GetFullPath(Path.Combine(outDir, dir, hint));
            keep.Add(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes = Serialize(text);
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) continue;
            File.WriteAllBytes(path, bytes);
        }
        foreach (var file in Directory.GetFiles(outDir, "*", SearchOption.AllDirectories))
            if (!keep.Contains(file)) File.Delete(file);
        foreach (var d in Directory.GetDirectories(outDir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
    }

    static byte[] Serialize(SourceText text)
    {
        using var stream = new MemoryStream();
        using (var writer = new StreamWriter(stream, text.Encoding!, 1024, leaveOpen: true))
            text.Write(writer);
        return stream.ToArray();
    }
}
