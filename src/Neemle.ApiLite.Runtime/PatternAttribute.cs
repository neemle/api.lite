namespace Neemle.ApiLite.Validation;

[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
public sealed class PatternAttribute : System.Attribute
{
    public PatternAttribute(string regex) { }

    public string? ErrorMessage { get; set; }

    public string? Code { get; set; }
}
