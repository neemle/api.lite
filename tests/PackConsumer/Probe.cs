using Neemle.Api.Lite.Validation;

namespace PackConsumer;

public sealed class ProbeDto
{
    [Required]
    public string? Name { get; set; }
}

public static class Probe
{
    public static Neemle.Api.Lite.Outcome<int> Ok() => Neemle.Api.Lite.Outcome<int>.Ok(1);
}
