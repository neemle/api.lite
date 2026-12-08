using PackCheck;

// Provenance: item APIL-60, pass FULL, round 2, exchange Q1, finding F4. The program the reviewer proposed (it called
// SourceWiring.Expect by reflection with three diagnostics whose path holds the phrase) placed as a registered row of
// this harness: layout and wiring only.
internal static partial class ReviewTests
{
    private static (string Name, Action Run)[] WiringRows() =>
    [
        ("review2-wiring-diagnostic-path-isolation", WiringDiagnosticPathIsolation),
    ];

    static void WiringDiagnosticPathIsolation()
    {
        var expect = typeof(SourceWiring).GetMethod("Expect", PrivateStatic)
            ?? throw new InvalidOperationException("SourceWiring.Expect not found.");
        var cases = new[]
        {
            (Head: "COMPOSER_RESTORED ", Phrase: "is missing"),
            (Head: "JSONLITE_RESTORED ", Phrase: "is missing"),
            (Head: "JSONLITE_CACHE ", Phrase: "is not the committed"),
        };
        var accepted = new List<string>();
        foreach (var test in cases)
        {
            var diagnostic = test.Head + "/tmp/" + test.Phrase + "/cache/package.nupkg is unreadable";
            var faults = (IEnumerable<string>)expect.Invoke(
                null, ["diagnostic isolation", test.Head, test.Phrase, new List<string> { diagnostic }])!;
            if (!faults.Any()) accepted.Add(diagnostic);
        }

        Assert(accepted.Count == 0,
            "SourceWiring.Expect accepted a diagnostic whose phrase is only in its path: "
            + string.Join(" | ", accepted));
    }
}
