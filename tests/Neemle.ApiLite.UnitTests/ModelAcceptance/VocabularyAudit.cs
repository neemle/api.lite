namespace Neemle.ApiLite.Tests;

internal static class VocabularyAudit
{
    internal const string MigrationPage = "docs/migration-model-declaration.md";

    internal static readonly string[] Words = ["tenant", "workspace"];

    internal static readonly string[] AllowList = [MigrationPage];

    private static readonly string[] Skipped = ["bin", "obj", ".git", ".vs", ".dev-data", ".dev-temp", "node_modules"];

    internal static string[] InText(string text)
    {
        var found = new List<string>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
            foreach (var word in Words.Where(w => lines[i].Contains(w, StringComparison.OrdinalIgnoreCase)))
                found.Add($"{i + 1}:{word}");
        return [.. found];
    }

    internal static string[] Files(string root, params string[] entries) =>
        [.. entries.SelectMany(entry => Expand(root, entry)).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    internal static string[] InTree(string root, params string[] entries) =>
        [.. Files(root, entries).Where(file => !AllowList.Contains(file))
            .SelectMany(file => InText(File.ReadAllText(Path.Combine(root, file))).Select(hit => file + ":" + hit))];

    private static IEnumerable<string> Expand(string root, string entry)
    {
        var path = Path.Combine(root, entry);
        if (File.Exists(path)) return IsText(path) ? [entry] : [];
        if (!Directory.Exists(path)) throw new DirectoryNotFoundException("the audit entry is absent: " + entry);
        return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.Split('/').Any(part => Skipped.Contains(part)))
            .Where(file => IsText(Path.Combine(root, file)));
    }

    private static bool IsText(string path)
    {
        using var stream = File.OpenRead(path);
        var head = new byte[4096];
        var count = stream.Read(head, 0, head.Length);
        return !head.AsSpan(0, count).Contains((byte)0);
    }
}
