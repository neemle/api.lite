namespace Neemle.ApiLite.Validation;

[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
public sealed class MinItemsAttribute : System.Attribute
{
    public MinItemsAttribute(int count) { }

    public string? ErrorMessage { get; set; }

    public string? Code { get; set; }
}
