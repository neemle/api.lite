using System.Text.RegularExpressions;
using static PackCheck.ConsumerKit;
using static PackCheck.PeerReadKit;

namespace PackCheck;

// CONSUMER PR (APIL-40), hosts no peer of which gives ApiLite anything: reading on and reading off write the same
// files and report the same diagnostics, with no PRECOMPILE010, 011 or 012 (CONSUMER_PR_UNCHANGED). The framework
// generators, the demo, demo-phone and peer types nobody reads.
internal static class PeerReadUnchanged
{
    static readonly string[] Warnings = ["PRECOMPILE010", "PRECOMPILE011", "PRECOMPILE012"];

    internal static void Frameworks(ConsumerContext ctx)
    {
        Compare(ctx, "rdg", name => Framework(ctx, name,
                "<EnableRequestDelegateGenerator>true</EnableRequestDelegateGenerator>"),
            "Microsoft.AspNetCore.Http.RequestDelegateGenerator", "System.Text.RegularExpressions.Generator",
            "Microsoft.Extensions.Logging.Generators", "Microsoft.CodeAnalysis.Razor.Compiler");
        Compare(ctx, "stj", name => Framework(ctx, name, "<ApiLiteJson>stj</ApiLiteJson>"),
            "System.Text.Json.SourceGeneration");
    }

    internal static void Demos(ConsumerContext ctx)
    {
        Compare(ctx, "demo", name => Copy(ctx, name, "demo"));
        Compare(ctx, "demophone", name => Copy(ctx, name, "demo-phone"));
    }

    internal static void UnusedTypes(ConsumerContext ctx)
    {
        if (Peer(ctx, "Unused", PeerReadSources.Emitting(PeerReadSources.Unused), ctx.Roslyn) is not { } peer) return;
        Compare(ctx, "unused", name => Project(ctx, name, "", Analyzer(peer), ("Host.cs", PeerReadSources.UnusedHost)),
            "Unused");
    }

    static string Framework(ConsumerContext ctx, string name, string properties)
    {
        var dir = Consumer(ctx, name);
        File.Delete(Path.Combine(dir, "Probe.cs"));
        File.WriteAllText(Path.Combine(dir, "Consumer.csproj"), PeerReadSources.FrameworkProject
            .Replace("__PROPERTIES__", properties).Replace("__VERSION__", ctx.Version));
        File.WriteAllText(Path.Combine(dir, "Host.cs"), PeerReadSources.Framework);
        File.WriteAllText(Path.Combine(dir, "View.razor"), "<p>view</p>\n@code { int count = 1; }\n");
        return dir;
    }

    // A copy of the demo's project and sources, on the packed version.
    static string Copy(ConsumerContext ctx, string name, string demo)
    {
        var dir = Consumer(ctx, name);
        File.Delete(Path.Combine(dir, "Probe.cs"));
        File.Delete(Path.Combine(dir, "Consumer.csproj"));
        var folder = Path.Combine(ctx.Root, demo);
        foreach (var source in Directory.GetFiles(folder, "*.cs"))
            File.Copy(source, Path.Combine(dir, Path.GetFileName(source)));
        var project = Directory.GetFiles(folder, "*.csproj").Single();
        File.WriteAllText(Path.Combine(dir, Path.GetFileName(project)), Regex.Replace(
            File.ReadAllText(project), "(Include=\"Neemle\\.ApiLite\" Version=\")[^\"]*", "${1}" + ctx.Version));
        return dir;
    }

    // The same host built with reading on and with reading off, each in a folder of its own. ran: analyzer assemblies
    // the runner was given, so that "nothing changed" is said of a run that had them.
    static void Compare(ConsumerContext ctx, string name, Func<string, string> host, params string[] ran)
    {
        var on = host($"pr-{name}-on");
        var off = host($"pr-{name}-off");
        var read = Build(on, ctx.Cache, PreCompile);
        var plain = Build(off, ctx.Cache, PreCompile, ReadOff);
        Expect(ctx.Failures, $"PR {name}, reading on", read, true);
        Expect(ctx.Failures, $"PR {name}, reading off", plain, true);
        SameFiles(ctx.Failures, "CONSUMER_PR_UNCHANGED " + name, off, on);
        if (Codes(read) != Codes(plain))
            ctx.Failures.Add($"CONSUMER_PR_UNCHANGED {name}: reading on reports [{Codes(read)}], off [{Codes(plain)}]");
        foreach (var code in Warnings.Where(c => Count(read, c) != 0))
            ctx.Failures.Add($"CONSUMER_PR_UNCHANGED {name}: {code}:\n" + Tail(read.Output));
        Given(ctx.Failures, name, on, ran);
    }

    static void Given(List<string> failures, string name, string dir, string[] ran)
    {
        var list = Directory.Exists(Path.Combine(dir, "obj"))
            ? Directory.GetFiles(Path.Combine(dir, "obj"), "peers.txt", SearchOption.AllDirectories)
            : [];
        var lines = list.Length == 1 ? File.ReadAllLines(list[0]) : [];
        if (lines.Length == 0) failures.Add($"CONSUMER_PR_UNCHANGED {name}: the runner was given no peer list");
        foreach (var assembly in ran)
            if (!lines.Any(l => l.StartsWith("analyzer=", StringComparison.Ordinal)
                    && l.EndsWith(assembly + ".dll", StringComparison.Ordinal)))
                failures.Add($"CONSUMER_PR_UNCHANGED {name}: {assembly} is not in the runner's peer list");
    }
}
