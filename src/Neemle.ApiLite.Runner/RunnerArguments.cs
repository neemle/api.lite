namespace Neemle.ApiLite.Runner;

// The command line past the three positional arguments: Key=Value pairs, written out or in an @file, and the list of
// the other generators of the project (peers:<file>), which only the pre-compile target passes.
internal sealed record RunnerArguments(
    string OutDir, Dictionary<string, string> Options, Dictionary<string, string> BuildProperties, string? PeerList)
{
    internal const string PeerPrefix = "peers:";

    public static RunnerArguments Read(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        // The build properties keep each key as written: a generator reads a property by its exact name, so a key that
        // an earlier spelling of the same name would absorb stays a property of its own.
        var buildProperties = new Dictionary<string, string>(StringComparer.Ordinal);
        string? peers = null;
        foreach (var arg in args.Skip(3))
        {
            if (arg.StartsWith(PeerPrefix, StringComparison.Ordinal)) peers = arg[PeerPrefix.Length..];
            else
                foreach (var pair in Pairs(arg))
                    Add(pair, options, buildProperties);
        }
        // The runner's own word to the ApiLite generators that this run is its own; no build property sets it.
        buildProperties[Neemle.ApiLite.Generator.ApiLiteBindings.TypedHandlersKey] = "true";
        return new RunnerArguments(Path.GetFullPath(args[0]), options, buildProperties, peers);
    }

    static string[] Pairs(string arg) =>
        arg.StartsWith('@') && File.Exists(arg[1..]) ? File.ReadAllLines(arg[1..]) : [arg];

    static void Add(string pair, Dictionary<string, string> options, Dictionary<string, string> buildProperties)
    {
        var cut = pair.IndexOf('=');
        if (cut <= 0) return;
        options[pair[..cut]] = pair[(cut + 1)..];
        if (GlobalOptionsProvider.Forwards(pair[..cut])) buildProperties[pair[..cut]] = pair[(cut + 1)..];
    }
}
