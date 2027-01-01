namespace Neemle.ApiLite.Tests;

public sealed class GateVerdicts
{
    public static readonly Guid Tenant = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public HashSet<string> Refused { get; } = new(StringComparer.Ordinal);

    public int StageStatus { get; set; }

    public bool Grants(string question) => !Refused.Contains(question);
}
