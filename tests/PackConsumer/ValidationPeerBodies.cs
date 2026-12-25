using Neemle.ApiLite;
using Neemle.ApiLite.Validation;

namespace PackConsumer.ValidatedPeer;

// Consumer V (PackCheck), the peer arm: a peer generator completes the partial property Code with [MinLength(3)] and
// adds the property Extra with the same rule. The ApiLite generators never see either. The entry point exits with 0
// only when the documented limits hold in the running program.

[AttributeUsage(AttributeTargets.Class)]
public sealed class PeerRulesAttribute : Attribute { }

[PeerRules]
public partial class PeerRuled
{
    [Required]
    public string? Name { get; set; }

    public partial string Code { get; set; }
}

[ApiController("peer-rules")]
public sealed class PeerRuledController
{
    [Post("go")]
    public Task<Outcome<int>> Go(PeerRuled body) => Task.FromResult(Outcome<int>.Ok(1));
}

public static class EntryPoint
{
    public static int Main()
    {
        var added = typeof(PeerRuled).GetProperty("Code")!.IsDefined(typeof(MinLengthAttribute), false);
        var live = GeneratedValidation.Validate(new PeerRuled { Code = "a", Extra = "a" });
        var limit = GeneratedValidation.Validate(new PeerRuled { Name = "n", Code = "a", Extra = "a" });
        Console.WriteLine($"peer attribute present: {added}; control: {live}; short values: {limit ?? "accepted"}");
        return added && live == "Name is required" && limit is null ? 0 : 1;
    }
}
