using Plant = (string Name, string Xml, int Exit, string Text);

namespace CoverageGate;

// The self-test: Cobertura files written here, one per planted gap and one complete, through the same Run the stage
// uses (GateCases), and the exclusion guard over trees written here (GuardSelfTest). A complete report passes enforce;
// each planted gap fails it naming the gap and its share.
internal static class GateSelfTest
{
    internal static int Run()
    {
        var bad = new List<string>();
        var planted = 0;
        var dir = Directory.CreateTempSubdirectory("coverage-gate-").FullName;
        try
        {
            foreach (var plant in GateCases.All())
            {
                planted++;
                bad.AddRange(One(dir, plant));
            }
        }
        finally { Directory.Delete(dir, true); }
        bad.AddRange(GuardSelfTest.Run());
        foreach (var b in bad) Console.WriteLine("FAIL coverage gate self-test: " + b);
        if (bad.Count == 0)
            Console.WriteLine($"PASS coverage gate self-test: a complete report accepted, {planted - 1} planted gaps "
                + $"refused, {GuardSelfTest.Cases().Length} exclusion plants judged");
        return bad.Count == 0 ? 0 : 1;
    }

    private static List<string> One(string root, Plant plant)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Path.Combine(dir, "coverage.cobertura.xml"), plant.Xml);
        var output = new StringWriter();
        var exit = Gate.Run(true, dir, output);
        var bad = new List<string>();
        if (exit != plant.Exit) bad.Add($"{plant.Name}: exit {exit}, expected {plant.Exit}");
        if (!output.ToString().Contains(plant.Text, StringComparison.Ordinal))
            bad.Add($"{plant.Name}: the output does not say '{plant.Text}'");
        Directory.Delete(dir, true);
        return bad;
    }
}
