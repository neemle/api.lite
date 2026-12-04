namespace PackCheck;

// What every consumer arm is given: the repository root, the work and feed folders, the NuGet cache, the package version,
// the three pinned dependency versions and the list a failed check is added to.
internal sealed record ConsumerContext(
    string Root, string Work, string Feed, string Cache, string Version, string Composer, string Roslyn, string JsonLite,
    List<string> Failures);
