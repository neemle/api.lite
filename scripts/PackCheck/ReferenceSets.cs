using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Xml.Linq;

namespace PackCheck;

internal static class ReferenceSets
{
    const string RuntimeEntry = "lib/net10.0/Neemle.ApiLite.Runtime.dll";
    const string LockFileName = "packages.lock.json";
    static readonly string[] Roots = ["src", "tests", "demo", "demo-phone"];
    static readonly string[] MsBuildExtensions = [".csproj", ".props", ".targets"];
    static readonly HashSet<string> ItemNames = ["PackageReference", "GlobalPackageReference", "PackageVersion"];

    static readonly string[] RuntimeReferences =
    [
        "Microsoft.AspNetCore.Authentication.Abstractions", "Microsoft.AspNetCore.Authorization.Policy",
        "Microsoft.AspNetCore.Http", "Microsoft.AspNetCore.Http.Abstractions", "Microsoft.AspNetCore.Http.Extensions",
        "Microsoft.AspNetCore.Http.Features", "Microsoft.AspNetCore.Http.Results", "Microsoft.AspNetCore.Routing",
        "Microsoft.Extensions.DependencyInjection.Abstractions", "Microsoft.Extensions.Features",
        "Microsoft.Extensions.Hosting.Abstractions", "Microsoft.Extensions.Logging.Abstractions",
        "Microsoft.Extensions.Primitives", "Microsoft.Net.Http.Headers",
        "Neemle.JsonLite.Runtime", "System.Collections", "System.Collections.Immutable", "System.ComponentModel",
        "System.Diagnostics.DiagnosticSource", "System.Linq", "System.Memory", "System.Net.Http",
        "System.Net.Primitives", "System.Net.Security", "System.Runtime",
        "System.Runtime.InteropServices", "System.Security.Claims", "System.Security.Cryptography",
        "System.Text.Encoding.Extensions",
        "System.Text.Encodings.Web", "System.Text.Json", "System.Text.RegularExpressions", "System.Threading",
    ];

    static readonly string[] CodeGenerationPackages =
        ["Microsoft.CodeAnalysis.CSharp", "Neemle.CSharpComposer", "Neemle.JsonLite"];

    static readonly string[] TestRunnerPackages =
    [
        "Microsoft.NET.Test.Sdk", "coverlet.collector", "xunit", "xunit.runner.visualstudio", .. CodeGenerationPackages,
    ];

    static readonly string[] TestSupportLock =
    [
        "Microsoft.CodeAnalysis.Analyzers", "Microsoft.CodeAnalysis.CSharp", "Microsoft.CodeAnalysis.Common",
        "Neemle.CSharpComposer", "Neemle.JsonLite", "xunit", "xunit.abstractions", "xunit.analyzers", "xunit.assert",
        "xunit.core", "xunit.extensibility.core", "xunit.extensibility.execution",
    ];

    static readonly string[] TestRunnerLock =
    [
        "Microsoft.CodeAnalysis.Analyzers", "Microsoft.CodeAnalysis.CSharp", "Microsoft.CodeAnalysis.Common",
        "Microsoft.CodeCoverage", "Microsoft.NET.Test.Sdk", "Microsoft.TestPlatform.ObjectModel",
        "Microsoft.TestPlatform.TestHost", "Neemle.CSharpComposer", "Neemle.JsonLite", "Newtonsoft.Json",
        "coverlet.collector", "xunit", "xunit.abstractions", "xunit.analyzers", "xunit.assert", "xunit.core",
        "xunit.extensibility.core", "xunit.extensibility.execution", "xunit.runner.visualstudio",
    ];

    static readonly Dictionary<string, string[]> PackageReferences = new(StringComparer.Ordinal)
    {
        ["demo-phone/PhoneDemo.csproj"] = ["Neemle.ApiLite", "libphonenumber-csharp"],
        ["demo/ApiLiteDemo.csproj"] = ["Neemle.ApiLite"],
        ["src/Neemle.ApiLite.Generator/Neemle.ApiLite.Generator.csproj"] = CodeGenerationPackages,
        ["src/Neemle.ApiLite.Runner/Neemle.ApiLite.Runner.csproj"] = CodeGenerationPackages,
        ["src/Neemle.ApiLite.Runtime/Neemle.ApiLite.Runtime.csproj"] = ["Neemle.JsonLite"],
        ["src/Neemle.ApiLite/Neemle.ApiLite.csproj"] = CodeGenerationPackages,
        ["tests/Neemle.ApiLite.IntegrationTests/Neemle.ApiLite.IntegrationTests.csproj"] = TestRunnerPackages,
        ["tests/Neemle.ApiLite.TestSupport/Neemle.ApiLite.TestSupport.csproj"] = ["xunit", .. CodeGenerationPackages],
        ["tests/Neemle.ApiLite.UnitTests/Neemle.ApiLite.UnitTests.csproj"] = TestRunnerPackages,
    };

    static readonly Dictionary<string, string[]> LockedPackages = new(StringComparer.Ordinal)
    {
        ["tests/Neemle.ApiLite.IntegrationTests/packages.lock.json"] = TestRunnerLock,
        ["tests/Neemle.ApiLite.TestSupport/packages.lock.json"] = TestSupportLock,
        ["tests/Neemle.ApiLite.UnitTests/packages.lock.json"] = TestRunnerLock,
    };

    public static void Check(string root, string nupkg, List<string> failures)
    {
        CheckRuntime(nupkg, failures);
        var files = Files(root).ToList();
        CheckEach(files.Where(IsMsBuildFile), PackageReferences,
            p => ItemsOf(Path.Combine(root, p)), "PACKAGE_REFERENCES", failures);
        CheckEach(files.Where(IsLockFile), LockedPackages,
            p => LockedOf(Path.Combine(root, p)), "LOCKED_PACKAGES", failures);
    }

    static void CheckRuntime(string nupkg, List<string> failures)
    {
        using var zip = ZipFile.OpenRead(nupkg);
        if (zip.GetEntry(RuntimeEntry) is not { } entry) return;
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        copy.Position = 0;
        try
        {
            using var pe = new PEReader(copy);
            var md = pe.GetMetadataReader();
            var names = md.AssemblyReferences.Select(h => md.GetString(md.GetAssemblyReference(h).Name));
            Compare("RUNTIME_REFERENCES", RuntimeEntry, names, RuntimeReferences, failures);
        }
        catch (Exception e) when (e is BadImageFormatException or InvalidOperationException or ArgumentException)
        {
            failures.Add($"RUNTIME_REFERENCES {RuntimeEntry} holds no readable metadata ({e.GetType().Name})");
        }
    }

    static IEnumerable<string> Files(string root) =>
        Roots.Select(r => Path.Combine(root, r)).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(root))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(p => !p.Split('/').SkipLast(1).Any(s => s is "obj" or "bin"));

    static bool IsMsBuildFile(string path) =>
        MsBuildExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    static bool IsLockFile(string path) => Path.GetFileName(path) == LockFileName;

    static void CheckEach(
        IEnumerable<string> found, Dictionary<string, string[]> expected,
        Func<string, IEnumerable<string>> read, string code, List<string> failures)
    {
        foreach (var path in found.Union(expected.Keys).Order(StringComparer.Ordinal))
            Compare(code, path, read(path), expected.GetValueOrDefault(path, []), failures);
    }

    static IEnumerable<string> ItemsOf(string file)
    {
        if (!File.Exists(file)) return [];
        return XDocument.Load(file).Descendants().Where(e => ItemNames.Contains(e.Name.LocalName))
            .Select(e => (string?)e.Attribute("Include") ?? (string?)e.Attribute("Update"))
            .OfType<string>().ToList();
    }

    static IEnumerable<string> LockedOf(string file)
    {
        if (!File.Exists(file)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        if (!doc.RootElement.TryGetProperty("dependencies", out var frameworks)) return [];
        return frameworks.EnumerateObject().SelectMany(f => f.Value.EnumerateObject())
            .Where(p => p.Value.GetProperty("type").GetString() != "Project")
            .Select(p => p.Name).ToList();
    }

    static void Compare(
        string code, string subject, IEnumerable<string> actual, IEnumerable<string> expected, List<string> failures)
    {
        var have = actual.Distinct().Order(StringComparer.Ordinal).ToList();
        var want = expected.Distinct().Order(StringComparer.Ordinal).ToList();
        Console.WriteLine($"  {code} {subject}: {(have.Count == 0 ? "(none)" : string.Join(", ", have))}");
        foreach (var added in have.Except(want, StringComparer.Ordinal))
            failures.Add($"{code} {subject} has {added}, which the committed set does not list: "
                + "the dependency set changed");
        foreach (var gone in want.Except(have, StringComparer.Ordinal))
            failures.Add($"{code} {subject} no longer has {gone}, which the committed set lists: "
                + "the dependency set changed");
    }
}
