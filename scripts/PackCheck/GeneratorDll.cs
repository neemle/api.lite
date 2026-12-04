using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;

namespace PackCheck;

// APIL-45: the packed analyzers/dotnet/cs/Neemle.ApiLite.Generator.dll must still hold the analyzer of the peer-added
// member diagnostic and the generator of the manifest it compares with, each with its attribute: without
// [DiagnosticAnalyzer] the compiler never runs the analyzer, without [Generator] it never writes the manifest, and a
// build is green either way. The dll is read by METADATA (no load). The type name and the attribute are checked
// separately, so a rename and a dropped attribute are told apart. The self-test plants each failure in a copy of the
// real dll (a same-length rename of the type name or of the attribute's name in the metadata strings), so the pass on
// the real dll is proved against a background of failures.
internal static class GeneratorDll
{
    const string Entry = "analyzers/dotnet/cs/Neemle.ApiLite.Generator.dll";
    const string Namespace = "Neemle.ApiLite.Generator";
    const string Analyzer = "PeerAddedMemberAnalyzer";
    const string AnalyzerAttribute = "DiagnosticAnalyzerAttribute";
    const string Manifest = "SeenMembersGenerator";
    const string ManifestAttribute = "GeneratorAttribute";

    public static void CheckPacked(string nupkg, List<string> failures)
    {
        using var zip = ZipFile.OpenRead(nupkg);
        if (zip.GetEntry(Entry) is not { } entry) return; // MISSING_ENTRY already says so
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        var dll = copy.ToArray();
        var real = Check(dll);
        failures.AddRange(real);
        // The planted samples are made from the real assembly's own names: a real assembly that already fails has no
        // such names to rename, and its failure is the report.
        if (real.Count == 0) SelfTest(dll, failures);
    }

    public static List<string> Check(byte[] dll)
    {
        var failures = new List<string>();
        using var pe = new PEReader(new MemoryStream(dll));
        if (!pe.HasMetadata)
        {
            failures.Add($"ANALYZER_PRESENT {Entry} holds no metadata");
            failures.Add($"MANIFEST_GENERATOR_PRESENT {Entry} holds no metadata");
            return failures;
        }
        var md = pe.GetMetadataReader();
        Require(md, Analyzer, "Microsoft.CodeAnalysis.Diagnostics", AnalyzerAttribute, "[DiagnosticAnalyzer]",
            "ANALYZER_PRESENT", failures);
        Require(md, Manifest, "Microsoft.CodeAnalysis", ManifestAttribute, "[Generator]",
            "MANIFEST_GENERATOR_PRESENT", failures);
        return failures;
    }

    static void Require(
        MetadataReader md, string type, string attributeNamespace, string attribute, string shown, string code,
        List<string> failures)
    {
        var found = false;
        foreach (var handle in md.TypeDefinitions)
        {
            var definition = md.GetTypeDefinition(handle);
            if (md.GetString(definition.Namespace) != Namespace || md.GetString(definition.Name) != type) continue;
            found = true;
            var carries = definition.GetCustomAttributes().Select(md.GetCustomAttribute)
                .Any(a => AttributeIs(md, a.Constructor, attributeNamespace, attribute));
            if (!carries) failures.Add($"{code} {Namespace}.{type} is in the packed assembly but carries no {shown}");
        }
        if (!found) failures.Add($"{code} the packed assembly holds no type {Namespace}.{type}");
    }

    static bool AttributeIs(MetadataReader md, EntityHandle constructor, string attributeNamespace, string name)
    {
        EntityHandle owner = constructor.Kind switch
        {
            HandleKind.MemberReference => md.GetMemberReference((MemberReferenceHandle)constructor).Parent,
            HandleKind.MethodDefinition =>
                md.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType(),
            _ => default,
        };
        switch (owner.Kind)
        {
            case HandleKind.TypeReference:
                var reference = md.GetTypeReference((TypeReferenceHandle)owner);
                return md.GetString(reference.Namespace) == attributeNamespace && md.GetString(reference.Name) == name;
            case HandleKind.TypeDefinition:
                var definition = md.GetTypeDefinition((TypeDefinitionHandle)owner);
                return md.GetString(definition.Namespace) == attributeNamespace
                    && md.GetString(definition.Name) == name;
            default:
                return false;
        }
    }

    // A copy of the dll in which every occurrence of the ASCII text is replaced by the same-length text ending in x.
    static byte[] Rename(byte[] dll, string text)
    {
        var bytes = (byte[])dll.Clone();
        var needle = Encoding.ASCII.GetBytes(text);
        var renamed = Encoding.ASCII.GetBytes(text[..^1] + "x");
        var count = 0;
        for (var i = 0; i + needle.Length <= bytes.Length; i++)
        {
            if (!bytes.AsSpan(i, needle.Length).SequenceEqual(needle)) continue;
            renamed.CopyTo(bytes, i);
            count++;
            i += needle.Length - 1;
        }
        if (count == 0)
            throw new InvalidOperationException($"the packed assembly holds no '{text}' to plant a sample from");
        return bytes;
    }

    static void SelfTest(byte[] dll, List<string> failures)
    {
        var bad = new List<string>();
        var cases = PlantedCases(dll);
        foreach (var (name, sample, code, other, message) in cases)
            bad.AddRange(Refused(name, sample, code, other, message));
        foreach (var b in bad) failures.Add("GENERATOR_SELF_TEST " + b);
        if (bad.Count == 0)
            Console.WriteLine($"  generator assembly contract self-test: {cases.Length} planted failures refused, "
                + "the real assembly accepted");
    }

    static (string Name, byte[] Sample, string Code, string Other, string Message)[] PlantedCases(byte[] dll) =>
    [
        ("the analyzer without its attribute", Rename(dll, AnalyzerAttribute), "ANALYZER_PRESENT",
            "MANIFEST_GENERATOR_PRESENT", "carries no [DiagnosticAnalyzer]"),
        ("the attribute on another type name", Rename(dll, Analyzer), "ANALYZER_PRESENT",
            "MANIFEST_GENERATOR_PRESENT", "holds no type"),
        ("neither the type nor the attribute", Rename(Rename(dll, Analyzer), AnalyzerAttribute), "ANALYZER_PRESENT",
            "MANIFEST_GENERATOR_PRESENT", "holds no type"),
        ("the generator without its attribute", Rename(dll, ManifestAttribute), "MANIFEST_GENERATOR_PRESENT",
            "ANALYZER_PRESENT", "carries no [Generator]"),
        ("the attribute on another generator name", Rename(dll, Manifest), "MANIFEST_GENERATOR_PRESENT",
            "ANALYZER_PRESENT", "holds no type"),
        ("neither the generator nor the attribute", Rename(Rename(dll, Manifest), ManifestAttribute),
            "MANIFEST_GENERATOR_PRESENT", "ANALYZER_PRESENT", "holds no type"),
    ];

    // What a planted sample must show: its own code with its message, and not the other check's code.
    static List<string> Refused(string name, byte[] sample, string code, string other, string message)
    {
        var bad = new List<string>();
        var found = Check(sample);
        if (!found.Any(f => f.StartsWith(code + " ", StringComparison.Ordinal)
                && f.Contains(message, StringComparison.Ordinal)))
            bad.Add($"{name}: expected {code} ({message}), got [{string.Join("; ", found)}]");
        if (found.Any(f => f.StartsWith(other + " ", StringComparison.Ordinal)))
            bad.Add($"{name}: {other} fired as well, the two checks are not separate");
        return bad;
    }
}
