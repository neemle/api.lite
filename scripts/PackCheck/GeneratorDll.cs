using System.IO.Compression;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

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
    internal const string Entry = "analyzers/dotnet/cs/Neemle.ApiLite.Generator.dll";
    internal const string Namespace = "Neemle.ApiLite.Generator";
    internal const string Analyzer = "PeerAddedMemberAnalyzer";
    internal const string AnalyzerAttribute = "DiagnosticAnalyzerAttribute";
    internal const string Manifest = "SeenMembersGenerator";
    internal const string ManifestAttribute = "GeneratorAttribute";

    static readonly GeneratorContract AnalyzerContract = new(
        Analyzer, "Microsoft.CodeAnalysis.Diagnostics", AnalyzerAttribute, "[DiagnosticAnalyzer]", "ANALYZER_PRESENT");
    static readonly GeneratorContract ManifestContract = new(
        Manifest, "Microsoft.CodeAnalysis", ManifestAttribute, "[Generator]", "MANIFEST_GENERATOR_PRESENT");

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
        if (real.Count == 0) GeneratorDllPlants.SelfTest(dll, failures);
    }

    // The failures of the assembly's bytes. An entry the reader cannot read (empty, truncated, not a managed
    // assembly) is a failure of both checks, never an exception: a crash would name neither.
    public static List<string> Check(byte[] dll)
    {
        var failures = new List<string>();
        try
        {
            using var pe = new PEReader(new MemoryStream(dll));
            if (!pe.HasMetadata) return Unreadable("holds no metadata");
            var md = pe.GetMetadataReader();
            Require(md, AnalyzerContract, failures);
            Require(md, ManifestContract, failures);
        }
        catch (Exception e) when (e is BadImageFormatException or InvalidOperationException or ArgumentException)
        {
            return Unreadable("holds no readable metadata (" + e.GetType().Name + ")");
        }
        return failures;
    }

    static List<string> Unreadable(string why) =>
    [
        $"{AnalyzerContract.Code} {Entry} {why}",
        $"{ManifestContract.Code} {Entry} {why}",
    ];

    static void Require(MetadataReader md, GeneratorContract want, List<string> failures)
    {
        var found = false;
        foreach (var handle in md.TypeDefinitions)
        {
            var definition = md.GetTypeDefinition(handle);
            if (md.GetString(definition.Namespace) != Namespace || md.GetString(definition.Name) != want.Type) continue;
            found = true;
            var name = $"{want.Code} {Namespace}.{want.Type}";
            var attributes = definition.GetCustomAttributes().Select(md.GetCustomAttribute)
                .Where(a => AttributeIs(md, a.Constructor, want.AttributeNamespace, want.Attribute)).ToList();
            if (attributes.Count == 0) failures.Add($"{name} is in the packed assembly but carries no {want.Shown}");
            if ((definition.Attributes & TypeAttributes.Abstract) != 0)
                failures.Add($"{name} is abstract: the compiler cannot create it, so it never runs");
            if (want == AnalyzerContract && attributes.Count > 0 && !Languages(md, attributes[0]).Contains("C#"))
                failures.Add($"{name} carries {want.Shown} for no C# (languages: "
                    + $"[{string.Join(", ", Languages(md, attributes[0]))}]): the compiler runs it for C# only");
        }
        if (!found) failures.Add($"{want.Code} the packed assembly holds no type {Namespace}.{want.Type}");
    }

    // The languages of [DiagnosticAnalyzer(first, params additional)], read from the attribute's blob: the prolog,
    // the first language as a string, then the length and the strings of the params array.
    static List<string> Languages(MetadataReader md, CustomAttribute attribute)
    {
        var languages = new List<string>();
        var blob = md.GetBlobReader(attribute.Value);
        if (blob.ReadUInt16() != 1) return languages;
        if (blob.ReadSerializedString() is { } first) languages.Add(first);
        var count = blob.RemainingBytes >= 4 ? blob.ReadInt32() : 0;
        for (var i = 0; i < count && blob.RemainingBytes > 0; i++)
            if (blob.ReadSerializedString() is { } more) languages.Add(more);
        return languages;
    }

    internal static bool AttributeIs(
        MetadataReader md, EntityHandle constructor, string attributeNamespace, string name)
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
}
