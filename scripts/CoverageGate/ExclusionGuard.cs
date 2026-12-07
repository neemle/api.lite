using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Neemle.ApiLite.Tests;

namespace CoverageGate;

// The guard of what the measurement leaves out (APIL-15, section 702.1 and section 5.3.3). coverlet 10.1.1 drops a
// class or a method that carries ExcludeFromCodeCoverage or ExcludeFromCoverage (the second by name) and a whole
// assembly that carries the first as an assembly attribute, and the settings it reads can exclude by assembly, file or
// attribute, so a gate that only reads the report would see a smaller measured set and pass it. The guard fails the
// stage when src holds one of those names as code, when a runsettings, project, props or targets file holds an
// Exclude, ExcludeByFile or ExcludeByAttribute element or an Include or Update attribute that names one of them
// (AssemblyAttribute, Using with an Alias), when a project of src compiles source and is not in Gate.Shipped (nothing
// ships ungated), or when a link to a folder lies under the tree (it is not followed). Allowed is the list of waivers:
// each entry is a section 5.3.3 waiver, written as "<path from the repository root>: <finding>"; it is empty today.
//
// GeneratedCode and CompilerGenerated are tripwires, not exclusions: coverlet 10.1.1 was observed to keep hand-written
// code that carries them (class and method alike). Hand-written use is an anomaly in this library and a collector
// upgrade could start honouring them (the lock file pins the version), so they are flagged as a cheap alarm. Obsolete
// is not flagged: it changes nothing in the report.
//
// The source is read through CodeLexer (the one the package checks use), so a name in a comment, a string or inside a
// longer identifier (GeneratedCodeAnalysisFlags) is not a finding. Limits: the guard knows the forms above; an
// Include filter that narrows a namespace of an assembly, SkipAutoProps and a name reached through an MSBuild property
// are not seen (an Include that drops an assembly shows as an absent assembly in the gate), nor an attribute name
// spelled with a unicode escape in C#.
internal static class ExclusionGuard
{
    // The two attributes that drop code and the two tripwires; a trailing "Attribute" is not part of a name.
    internal static readonly string[] Attributes =
        ["ExcludeFromCodeCoverage", "ExcludeFromCoverage", "GeneratedCode", "CompilerGenerated"];

    internal static readonly string[] Elements = ["Exclude", "ExcludeByFile", "ExcludeByAttribute"];

    internal static readonly string[] Allowed = [];

    private static readonly string[] SettingsFiles = [".runsettings", ".csproj", ".props", ".targets"];

    private static readonly string[] NamingAttributes = ["Include", "Update"];

    private static readonly Regex Words = new(@"[\p{L}\p{N}_]+");

    internal static int Run(string root, TextWriter output)
    {
        var found = Check(root, Allowed);
        foreach (var finding in found) output.WriteLine("GUARD " + finding);
        output.WriteLine(found.Count == 0
            ? "PASS coverage exclusion guard: nothing in src or the coverage settings leaves code out"
            : $"FAIL coverage exclusion guard: {found.Count}");
        return found.Count == 0 ? 0 : 1;
    }

    // The findings under root, "<relative path>: <name>", that are not on the allow-list.
    internal static List<string> Check(string root, string[] allowed)
    {
        var tree = GuardWalk.Walk(root);
        var relatives = tree.Files.ToDictionary(f => f, f => Relative(root, f));
        var found = tree.Links.Select(l => $"{Relative(root, l)}: symlink not followed").ToList();
        foreach (var (file, relative) in relatives)
            found.AddRange(Names(file, relative).Select(n => $"{relative}: {n}"));
        found.AddRange(relatives.Values.Select(Ungated).OfType<string>());
        return found.Distinct().Where(f => !allowed.Contains(f)).ToList();
    }

    private static string Relative(string root, string path) => Path.GetRelativePath(root, path).Replace('\\', '/');

    // "src/<P>: compiles source, not gated" for a source file of a project that is not a shipped assembly.
    private static string? Ungated(string relative)
    {
        var parts = relative.Split('/');
        var isProjectSource = parts.Length >= 3 && parts[0] == "src" && Path.GetExtension(relative) == ".cs";
        return isProjectSource && !Gate.Shipped.Contains(parts[1])
            ? $"src/{parts[1]}: compiles source, not gated" : null;
    }

    private static IEnumerable<string> Names(string file, string relative)
    {
        var extension = Path.GetExtension(file);
        if (extension == ".cs" && relative.StartsWith("src/", StringComparison.Ordinal)) return InCode(file);
        return SettingsFiles.Contains(extension) ? InSettings(file) : [];
    }

    private static IEnumerable<string> InCode(string file) =>
        CodeLexer.Lex(File.ReadAllText(file)).Where(t => t.Kind == CodeToken.Kinds.Word)
            .Select(t => Guarded(t.Text.TrimStart('@'))).OfType<string>();

    private static string? Guarded(string word) => Attributes.FirstOrDefault(a => word == a || word == a + "Attribute");

    private static IEnumerable<string> InSettings(string file)
    {
        try
        {
            var all = XDocument.Load(file).Descendants().ToList();
            return all.Select(e => e.Name.LocalName).Where(Elements.Contains).Concat(all.SelectMany(Naming)).ToList();
        }
        catch (XmlException)
        {
            return ["not readable as XML"];
        }
    }

    // "Include names X" for an Include or Update attribute whose value holds a guarded name as a word.
    private static IEnumerable<string> Naming(XElement element) =>
        element.Attributes().Where(a => NamingAttributes.Contains(a.Name.LocalName))
            .SelectMany(a => Words.Matches(a.Value).Select(m => (a.Name.LocalName, Name: Guarded(m.Value))))
            .Where(n => n.Name is not null).Select(n => $"{n.LocalName} names {n.Name}");

}
