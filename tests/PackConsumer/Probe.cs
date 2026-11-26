using Neemle.ApiLite.Validation;

namespace PackConsumer;

public sealed class ProbeDto
{
    [Required]
    public string? Name { get; set; }
}

public static class Probe
{
    public static Neemle.ApiLite.Outcome<int> Ok() => Neemle.ApiLite.Outcome<int>.Ok(1);
}
