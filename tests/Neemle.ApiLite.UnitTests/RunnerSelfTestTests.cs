using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Runner;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P2 (Runner, unit stage): the runner's self-test against runners that misbehave. The self-test ships in the
// runner and the integration stage runs it against the real one, where it passes; here it is handed an entry point
// that does nothing and one that corrupts what the real one wrote, so that every failure it can report is reported.
[Trait("Layer", "Unit")]
// Both swap the process-wide Console.Out, so the two classes run one after the other.
[Collection("ProcessConsole")]
public sealed class RunnerSelfTestTests
{
    private static (int Exit, string Text) Run(RunnerEntry entry)
    {
        var original = Console.Out;
        var writer = new StringWriter();
        Console.SetOut(writer);
        try { return (SelfTest.Run(entry), writer.ToString().Replace("\r\n", "\n")); }
        finally { Console.SetOut(original); }
    }

    // The real runner, then each file below the out folder overwritten and a stale file planted.
    private static int Corrupting(string[] args, IReadOnlyList<ISourceGenerator> generators, TextWriter output)
    {
        var exit = Neemle.ApiLite.Runner.Runner.Execute(args, generators, output);
        if (Directory.Exists(args[0]))
            foreach (var file in Directory.GetFiles(args[0], "*", SearchOption.AllDirectories))
                File.WriteAllText(file, "corrupted\n");
        Directory.CreateDirectory(Path.Combine(args[0], "Stale"));
        File.WriteAllText(Path.Combine(args[0], "Stale", "Old.g.cs"), "old");
        return exit;
    }

    [Fact(DisplayName = "a runner that does nothing fails every check of the self-test, and the self-test says so")]
    public void A_silent_runner_fails_every_check()
    {
        var (exit, text) = Run((_, _, _) => 0);

        Assert.Equal(1, exit);
        Assert.EndsWith("Neemle.ApiLite.Runner self-test FAIL\n", text);
        Assert.Contains("SELF-TEST FAIL: a throwing generator: exit 0, expected 1: \n", text);
        Assert.Contains("SELF-TEST FAIL: a throwing generator: output lacks 'PlantedThrowingGenerator': \n", text);
        Assert.Contains(
            "SELF-TEST FAIL: a ApiLite option passed to the runner: output lacks '1 generated file(s)': ", text);
        Assert.Contains("did not reach the generator as build_property.ApiLiteProbe", text);
        Assert.Contains("in an options file did not reach the generator", text);
        Assert.Contains("with no option given the generator must see none", text);
        Assert.Contains("the real ValidationGenerator emitted no ApiLite.Validators.g.cs", text);
        Assert.Contains("the emitting generator's file is not at <out>/<GeneratorTypeFullName>/<hint>", text);
        Assert.DoesNotContain("an unchanged generated file was rewritten", text);
    }

    [Fact(DisplayName = "a runner that rewrites unchanged files, keeps stale ones and writes the wrong text is caught")]
    public void A_corrupting_runner_is_caught()
    {
        var (exit, text) = Run(Corrupting);

        Assert.Equal(1, exit);
        Assert.EndsWith("Neemle.ApiLite.Runner self-test FAIL\n", text);
        Assert.Contains("did not reach the generator as build_property.ApiLiteProbe", text);
        Assert.Contains("in an options file did not reach the generator", text);
        Assert.Contains("with no option given the generator must see none", text);
        Assert.Contains("an unchanged generated file was rewritten (its timestamp moved)", text);
        Assert.Contains("a stale file was not removed", text);
        Assert.DoesNotContain("the emitting generator's file is not at", text);
    }

    [Fact(DisplayName = "the real runner passes its own self-test")]
    public void The_real_runner_passes()
    {
        var (exit, text) = Run(Neemle.ApiLite.Runner.Runner.Execute);

        Assert.Equal(0, exit);
        Assert.Equal("Neemle.ApiLite.Runner self-test PASS\n", text);
    }
}
