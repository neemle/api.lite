namespace CoverageGate;

// The Cobertura text the self-test plants: one package per assembly, each with the gap its Gap names. Written by hand
// here, in the shape coverlet writes, never taken from a real report (section 0.17).
internal static class CoberturaSamples
{
    // The size of the near-100% plants: one miss in 30000 is 99.997%, which a rounding to two places reads as 100.
    internal const int Many = 30000;

    internal static string Doc(IEnumerable<string> packages) =>
        "<coverage><packages>" + string.Concat(packages) + "</packages></coverage>";

    internal static string Package(string name, Gap gap) => gap == Gap.Empty
        ? $"<package name=\"{name}\"><classes /></package>"
        : $"<package name=\"{name}\"><classes><class name=\"{name}.C\" filename=\"C.cs\"><methods>"
            + Methods(gap) + "</methods></class></classes></package>";

    private static string Methods(Gap gap) => gap switch
    {
        Gap.Line => Method("M", Line(1, 0, "100% (2/2)") + Line(2, 1)),
        Gap.Branch => Method("M", Line(1, 1, "50% (1/2)") + Line(2, 1)),
        Gap.Method => Method("M", Line(1, 0, "100% (2/2)") + Line(2, 0)),
        Gap.SecondMethod => Whole() + Method("N", Line(9, 0)),
        Gap.SharedLine => Whole() + Method("N", Line(1, 1, "50% (1/2)")),
        _ => Near(gap),
    };

    private static string Near(Gap gap) => gap switch
    {
        Gap.NearLine => Method("M", string.Concat(Enumerable.Range(1, Many).Select(i => Line(i, i == Many ? 0 : 1)))),
        Gap.NearBranch => Method("M", Line(1, 1, "99.99% (29999/30000)") + Line(2, 1)),
        Gap.NearMethod => string.Concat(
            Enumerable.Range(1, Many).Select(i => Method($"M{i}", Line(i, i == 1 ? 0 : 1)))),
        _ => Whole(),
    };

    private static string Whole() => Method("M", Line(1, 1, "100% (2/2)") + Line(2, 1));

    private static string Method(string name, string lines) =>
        $"<method name=\"{name}\" signature=\"()\"><lines>{lines}</lines></method>";

    private static string Line(int number, int hits, string? condition = null) => condition is null
        ? $"<line number=\"{number}\" hits=\"{hits}\" />"
        : $"<line number=\"{number}\" hits=\"{hits}\" branch=\"True\" condition-coverage=\"{condition}\" />";
}
