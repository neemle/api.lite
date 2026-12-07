// The loop of the review tests, apart from the tests (APIL-60, audit F1 of 4d90753): a run in which no test ran, or in
// which fewer ran than were asked for, is a failure and not an empty pass. SelfTest holds the loop to that with lists
// of its own before the real list runs, so a harness whose list or loop was emptied cannot report a pass. The list
// itself is pinned (QA O1 of ebe6ba9): a run whose registered count is not the pinned total fails, so a row deleted
// from the list, or a range of rows left out of it, cannot pass as a smaller green run.
internal static class Harness
{
    // Runs the tests (all of them, or those named in args) and returns the exit status: 0 when every one that was asked
    // for ran and passed, 1 when one failed, when the count registered is not the pinned total `registered`, or when
    // the count that ran is not the count asked for (none at all included), 2 for a name that is no test.
    internal static int Run(IReadOnlyList<(string Name, Action Run)> tests, string[] args, TextWriter output,
        TextWriter error, int registered)
    {
        if (tests.Count != registered)
        {
            error.WriteLine($"FAIL harness: {tests.Count} test(s) are registered and the pinned total is {registered}; "
                + "a row added to or removed from the list changes the pin in the same commit");
            return 1;
        }

        var names = args.ToHashSet(StringComparer.Ordinal);
        var unknown = names.Except(tests.Select(t => t.Name), StringComparer.Ordinal).ToArray();
        if (unknown.Length != 0)
        {
            error.WriteLine("Unknown test(s): " + string.Join(", ", unknown));
            return 2;
        }

        var (ran, failed) = RunEach(tests, names, output, error);
        output.WriteLine($"{ran - failed}/{ran} passed; {failed} failed.");
        return Verdict(ran, failed, names.Count == 0 ? tests.Count : names.Count, error);
    }

    private static (int Ran, int Failed) RunEach(IReadOnlyList<(string Name, Action Run)> tests, HashSet<string> names,
        TextWriter output, TextWriter error)
    {
        int ran = 0, failed = 0;
        foreach (var (name, run) in tests)
        {
            if (names.Count != 0 && !names.Contains(name)) continue;
            ran++;
            try
            {
                run();
                output.WriteLine($"PASS {name}");
            }
            catch (Exception ex)
            {
                failed++;
                error.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return (ran, failed);
    }

    private static int Verdict(int ran, int failed, int asked, TextWriter error)
    {
        if (ran != 0 && ran == asked) return failed == 0 ? 0 : 1;
        error.WriteLine($"FAIL harness: {ran} test(s) ran and {asked} were asked for; a run of none, or of fewer than "
            + "the registered tests, is no pass");
        return 1;
    }

    // The loop against lists of its own: the status each must give. Returns 0 when all hold, else 1 after naming them.
    internal static int SelfTest()
    {
        var (pass, fail) = (new Action(() => { }), new Action(() => throw new InvalidOperationException("planted")));
        (string Name, Action Run)[] none = [], one = [("a", pass)], two = [("a", pass), ("b", fail)];
        (string Name, Action Run)[] twice = [("a", pass), ("a", pass)];
        var cases = new (string Name, int Expected, Func<int> Status)[]
        {
            ("no test registered", 1, () => Status(none, [])),
            ("the tests asked for are none of the registered", 2, () => Status(one, ["z"])),
            ("one passing test", 0, () => Status(one, [])),
            ("a failing test among the registered", 1, () => Status(two, [])),
            ("only the passing test asked for", 0, () => Status(two, ["a"])),
            ("one name asked for that runs two tests", 1, () => Status(twice, ["a"])),
            // The lists of these rows hold passing tests only, so the status is the pin's and nothing else's.
            ("fewer registered than the pinned total", 1, () => Run(one, [], Null, Null, 2)),
            ("more registered than the pinned total", 1, () => Run(twice, [], Null, Null, 1)),
            ("the pinned total registered, all passing", 0, () => Run(twice, [], Null, Null, 2)),
            ("the pinned total registered, one asked for", 0, () => Run(one, ["a"], Null, Null, 1)),
        };
        var wrong = cases.Where(c => c.Status() != c.Expected).Select(c => c.Name).ToList();
        foreach (var name in wrong) Console.Error.WriteLine($"FAIL harness self-test: {name}");
        return wrong.Count == 0 ? 0 : 1;
    }

    private static int Status((string Name, Action Run)[] tests, string[] args) =>
        Run(tests, args, Null, Null, tests.Length);

    private static readonly TextWriter Null = TextWriter.Null;
}
