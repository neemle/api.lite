using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;

namespace PackCheck;

// The self-test of GeneratorDll (APIL-45, APIL-68): each failure the contract check is meant to catch is planted in a
// copy of the real dll, and the check must refuse the copy with its own code and message and without the other
// check's code, while it accepts the real dll. A plant edits the bytes where the metadata reader says they are (a
// type's flags, an attribute's blob) or renames a metadata string to a same-length one, so a plant is never a guess.
internal static class GeneratorDllPlants
{
    internal static void SelfTest(byte[] dll, List<string> failures)
    {
        var bad = new List<string>();
        var cases = PlantedCases(dll);
        foreach (var (name, sample, code, other, message) in cases)
            bad.AddRange(Refused(name, sample, code, other, message));
        var unreadable = UnreadableSamples(dll);
        foreach (var (name, sample) in unreadable) bad.AddRange(RefusedAsUnreadable(name, sample));
        foreach (var b in bad) failures.Add("GENERATOR_SELF_TEST " + b);
        if (bad.Count == 0)
            Console.WriteLine($"  generator assembly contract self-test: {cases.Length + unreadable.Length} planted "
                + "failures refused, the real assembly accepted");
    }

    static (string Name, byte[] Sample, string Code, string Other, string Message)[] PlantedCases(byte[] dll) =>
    [
        ("the analyzer without its attribute", Rename(dll, GeneratorDll.AnalyzerAttribute), "ANALYZER_PRESENT",
            "MANIFEST_GENERATOR_PRESENT", "carries no [DiagnosticAnalyzer]"),
        ("the attribute on another type name", Rename(dll, GeneratorDll.Analyzer), "ANALYZER_PRESENT",
            "MANIFEST_GENERATOR_PRESENT", "holds no type"),
        ("neither the type nor the attribute", Rename(Rename(dll, GeneratorDll.Analyzer),
            GeneratorDll.AnalyzerAttribute), "ANALYZER_PRESENT", "MANIFEST_GENERATOR_PRESENT", "holds no type"),
        ("an analyzer registered for another language only", OtherLanguage(dll), "ANALYZER_PRESENT",
            "MANIFEST_GENERATOR_PRESENT", "for no C#"),
        ("an abstract analyzer", MakeAbstract(dll, GeneratorDll.Analyzer), "ANALYZER_PRESENT",
            "MANIFEST_GENERATOR_PRESENT", "is abstract"),
        ("the generator without its attribute", Rename(dll, GeneratorDll.ManifestAttribute),
            "MANIFEST_GENERATOR_PRESENT", "ANALYZER_PRESENT", "carries no [Generator]"),
        ("the attribute on another generator name", Rename(dll, GeneratorDll.Manifest),
            "MANIFEST_GENERATOR_PRESENT", "ANALYZER_PRESENT", "holds no type"),
        ("neither the generator nor the attribute", Rename(Rename(dll, GeneratorDll.Manifest),
            GeneratorDll.ManifestAttribute), "MANIFEST_GENERATOR_PRESENT", "ANALYZER_PRESENT", "holds no type"),
        ("an abstract generator", MakeAbstract(dll, GeneratorDll.Manifest), "MANIFEST_GENERATOR_PRESENT",
            "ANALYZER_PRESENT", "is abstract"),
    ];

    // Entries the reader cannot read: both checks must fail on them, and the check must not throw.
    static (string Name, byte[] Sample)[] UnreadableSamples(byte[] dll) =>
    [
        ("an empty entry", []),
        ("an entry cut off after its headers", dll[..Math.Min(dll.Length, 1024)]),
        ("an entry that is text", Encoding.ASCII.GetBytes("this is not an assembly")),
    ];

    // What a planted sample must show: its own code with its message, and not the other check's code.
    static List<string> Refused(string name, byte[] sample, string code, string other, string message)
    {
        var bad = new List<string>();
        var found = GeneratorDll.Check(sample);
        if (!found.Any(f => f.StartsWith(code + " ", StringComparison.Ordinal)
                && f.Contains(message, StringComparison.Ordinal)))
            bad.Add($"{name}: expected {code} ({message}), got [{string.Join("; ", found)}]");
        if (found.Any(f => f.StartsWith(other + " ", StringComparison.Ordinal)))
            bad.Add($"{name}: {other} fired as well, the two checks are not separate");
        return bad;
    }

    // An unreadable sample fails both checks, each saying the entry holds no (readable) metadata.
    static List<string> RefusedAsUnreadable(string name, byte[] sample)
    {
        var bad = new List<string>();
        List<string> found;
        try
        {
            found = GeneratorDll.Check(sample);
        }
        catch (Exception e)
        {
            return [$"{name}: the check threw {e.GetType().Name}: {e.Message}"];
        }
        foreach (var code in new[] { "ANALYZER_PRESENT", "MANIFEST_GENERATOR_PRESENT" })
            if (!found.Any(f => f.StartsWith(code + " ", StringComparison.Ordinal)
                    && f.Contains("holds no ", StringComparison.Ordinal)))
                bad.Add($"{name}: expected {code} (holds no ... metadata), got [{string.Join("; ", found)}]");
        return bad;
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

    static TypeDefinitionHandle TypeNamed(MetadataReader md, string type) => md.TypeDefinitions.Single(h =>
        md.GetString(md.GetTypeDefinition(h).Namespace) == GeneratorDll.Namespace
        && md.GetString(md.GetTypeDefinition(h).Name) == type);

    // The type with the Abstract flag set in its TypeDef row (the low byte of the row's 4-byte flags, 0x80).
    static byte[] MakeAbstract(byte[] dll, string type)
    {
        using var pe = new PEReader(new MemoryStream(dll));
        var md = pe.GetMetadataReader();
        var row = MetadataTokens.GetRowNumber(TypeNamed(md, type));
        var at = pe.PEHeaders.MetadataStartOffset + md.GetTableMetadataOffset(TableIndex.TypeDef)
            + (row - 1) * md.GetTableRowSize(TableIndex.TypeDef);
        var bytes = (byte[])dll.Clone();
        bytes[at] |= (byte)System.Reflection.TypeAttributes.Abstract;
        return bytes;
    }

    // The analyzer's attribute blob, 01 00 | 02 'C' '#' | 00 00 00 00, with the language written as "VB".
    static byte[] OtherLanguage(byte[] dll)
    {
        using var pe = new PEReader(new MemoryStream(dll));
        var md = pe.GetMetadataReader();
        var definition = md.GetTypeDefinition(TypeNamed(md, GeneratorDll.Analyzer));
        var attribute = definition.GetCustomAttributes().Select(md.GetCustomAttribute).Single(a => GeneratorDll
            .AttributeIs(md, a.Constructor, "Microsoft.CodeAnalysis.Diagnostics", GeneratorDll.AnalyzerAttribute));
        var blob = pe.PEHeaders.MetadataStartOffset + md.GetHeapMetadataOffset(HeapIndex.Blob)
            + MetadataTokens.GetHeapOffset(attribute.Value);
        var language = blob + 1 + 2 + 1;
        var bytes = (byte[])dll.Clone();
        if (bytes[blob + 1] != 1 || bytes[blob + 2] != 0 || bytes[blob + 3] != 2 || bytes[language] != 'C'
            || bytes[language + 1] != '#')
            throw new InvalidOperationException("the analyzer's attribute blob is not [DiagnosticAnalyzer(\"C#\")]");
        bytes[language] = (byte)'V';
        bytes[language + 1] = (byte)'B';
        return bytes;
    }
}
