using Plant = (string Name, string Xml, int Exit, string Text);

namespace CoverageGate;

// The planted Cobertura reports of the self-test: a complete one, and for EACH shipped assembly one per gap, one with
// the assembly absent, and a report with nothing at all. The assembly list is written out here and read from nowhere
// else: the gate's own list is what these plants check, so a list cut or grown there shows as a failed plant.
internal static class GateCases
{
    internal static readonly string[] Shipped =
        ["Neemle.ApiLite.Generator", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runner"];

    internal static IEnumerable<Plant> All()
    {
        yield return ("complete", Report(null, Gap.None), 0, "PASS coverage gate");
        foreach (var target in Shipped)
        {
            foreach (var gap in Enum.GetValues<Gap>().Where(g => g != Gap.None))
                yield return ($"{gap} in {target}", Report(target, gap), 1, $"{target}: {Expected(gap)}");
            yield return ($"{target} absent", CoberturaSamples.Doc(Shipped.Where(n => n != target).Select(Whole)), 1,
                $"{target}: no coverage data");
        }
        yield return ("no report at all", "<coverage><packages /></coverage>", 1, "no coverage data");
    }

    // The text the gate must print for the gap: the count, and for the near-100% ones the share that is not 100.
    private static string Expected(Gap gap) => gap switch
    {
        Gap.Line => "lines 1/2",
        Gap.Branch => "branches 1/2",
        Gap.Method => "methods 0/1",
        Gap.SecondMethod => "methods 1/2",
        Gap.SharedLine => "branches 3/4",
        Gap.Empty => "nothing measured",
        Gap.NearLine => "lines 29999/30000 (99.997%)",
        Gap.NearBranch => "branches 29999/30000 (99.997%)",
        _ => "methods 29999/30000 (99.997%)",
    };

    private static string Whole(string name) => CoberturaSamples.Package(name, Gap.None);

    private static string Report(string? target, Gap gap) =>
        CoberturaSamples.Doc(Shipped.Select(n => CoberturaSamples.Package(n, n == target ? gap : Gap.None)));
}
