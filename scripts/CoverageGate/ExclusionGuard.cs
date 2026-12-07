using System.Xml;
using System.Xml.Linq;
using Neemle.ApiLite.Tests;

namespace CoverageGate;

// The guard of what the measurement leaves out (APIL-15, section 702.1 and section 5.3.3). coverlet drops a class or a
// method that carries one of five attributes, and the settings it reads can exclude by assembly, file or attribute, so
// a gate that only reads the report would see a smaller measured set and pass it. The guard fails the stage when src
// holds one of the attributes, or a runsettings, project, props or targets file holds an Exclude, ExcludeByFile or
// ExcludeByAttribute element, unless the finding is on Allowed. Allowed is the list of waivers: each entry is a
// section 5.3.3 waiver, written as "<path from the repository root>: <name>"; it is empty today.
//
// The source is read through CodeLexer (the one the package checks use), so a name in a comment, a string or inside a
// longer identifier (GeneratedCodeAnalysisFlags) is not a finding. Limits: the guard knows the forms above; an
// Include filter that narrows a namespace of an assembly is not seen (an Include that drops an assembly shows as an
// absent assembly in the gate).
internal static class ExclusionGuard
{
    // The two attributes coverlet looks for and the three its defaults drop; a trailing "Attribute" is not part of
    // a name.
    internal static readonly string[] Attributes =
        ["ExcludeFromCodeCoverage", "ExcludeFromCoverage", "GeneratedCode", "CompilerGenerated", "Obsolete"];

    internal static readonly string[] Elements = ["Exclude", "ExcludeByFile", "ExcludeByAttribute"];

    internal static readonly string[] Allowed = [];

    private static readonly string[] SettingsFiles = [".runsettings", ".csproj", ".props", ".targets"];

    private static readonly string[] Skipped = ["bin", "obj", ".git", ".dev-data", ".dev-temp", "artifacts"];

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
        var found = new List<string>();
        foreach (var file in Files(root))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            found.AddRange(Names(file, relative).Select(name => $"{relative}: {name}"));
        }
        return found.Distinct().Where(f => !allowed.Contains(f)).ToList();
    }

    private static IEnumerable<string> Files(string dir)
    {
        foreach (var file in Directory.EnumerateFiles(dir)) yield return file;
        foreach (var sub in Directory.EnumerateDirectories(dir))
            if (!Skipped.Contains(Path.GetFileName(sub)) && new DirectoryInfo(sub).LinkTarget is null)
                foreach (var file in Files(sub)) yield return file;
    }

    private static IEnumerable<string> Names(string file, string relative)
    {
        var extension = Path.GetExtension(file);
        if (extension == ".cs" && relative.StartsWith("src/", StringComparison.Ordinal)) return InCode(file);
        return SettingsFiles.Contains(extension) ? InSettings(file) : [];
    }

    private static IEnumerable<string> InCode(string file) =>
        CodeLexer.Lex(File.ReadAllText(file)).Where(t => t.Kind == CodeToken.Kinds.Word)
            .Select(t => Attributes.FirstOrDefault(a => Is(t.Text.TrimStart('@'), a))).OfType<string>();

    private static bool Is(string word, string attribute) => word == attribute || word == attribute + "Attribute";

    private static IEnumerable<string> InSettings(string file)
    {
        try
        {
            return XDocument.Load(file).Descendants().Select(e => e.Name.LocalName).Where(Elements.Contains).ToList();
        }
        catch (XmlException)
        {
            return ["not readable as XML"];
        }
    }
}
