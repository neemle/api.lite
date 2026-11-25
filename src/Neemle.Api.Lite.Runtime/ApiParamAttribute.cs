namespace Neemle.Api.Lite;

[System.AttributeUsage(
    System.AttributeTargets.Parameter | System.AttributeTargets.Property,
    AllowMultiple = false, Inherited = false)]
public sealed class ApiParamAttribute(string description) : System.Attribute
{
    public ApiParamAttribute() : this("") { }

    public string Description { get; } = description;

    public bool Single { get; set; }

    public string[] Values { get; set; } = [];

    public System.Type? ValuesFrom { get; set; }

    public System.Type? NumbersFrom { get; set; }

    public int MinLength { get; set; }

    public int MaxLength { get; set; }

    public double Minimum { get; set; }

    public double Maximum { get; set; }

    public string Format { get; set; } = "";
}
