namespace CoverageGate;

// The files the exclusion guard reads and the links it cannot read. bin and obj are build output at any depth (the
// default globs leave them out); .git, .dev-data, .dev-temp and artifacts are skipped only as direct children of the
// repository root, so a folder of such a name below a project is read. A link to a folder is not followed: it is
// returned, so the guard reports it.
internal static class GuardWalk
{
    private static readonly string[] Everywhere = ["bin", "obj"];

    private static readonly string[] AtRoot = [".git", ".dev-data", ".dev-temp", "artifacts"];

    internal static (List<string> Files, List<string> Links) Walk(string root)
    {
        var tree = (Files: new List<string>(), Links: new List<string>());
        Visit(root, true, tree);
        return tree;
    }

    private static void Visit(string dir, bool isRoot, (List<string> Files, List<string> Links) tree)
    {
        tree.Files.AddRange(Directory.EnumerateFiles(dir));
        foreach (var sub in Directory.EnumerateDirectories(dir))
        {
            var name = Path.GetFileName(sub);
            if (Everywhere.Contains(name) || (isRoot && AtRoot.Contains(name))) continue;
            if (new DirectoryInfo(sub).LinkTarget is not null) tree.Links.Add(sub);
            else Visit(sub, false, tree);
        }
    }
}
