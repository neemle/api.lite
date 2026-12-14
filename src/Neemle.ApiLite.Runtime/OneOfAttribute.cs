namespace Neemle.ApiLite.Validation;

[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
public sealed class OneOfAttribute : System.Attribute
{
    public OneOfAttribute(params string[] values) { }

    public OneOfAttribute(System.Type vocabulary) { }

    public string? ErrorMessage { get; set; }

    public string? Code { get; set; }
}
