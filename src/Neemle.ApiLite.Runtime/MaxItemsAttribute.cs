namespace Neemle.ApiLite.Validation;

[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
public sealed class MaxItemsAttribute : System.Attribute
{
    public MaxItemsAttribute(int count) { }

    public string? ErrorMessage { get; set; }

    public string? Code { get; set; }
}
