namespace Neemle.ApiLite.Declarations;

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class ApiLiteGateAttribute(Type hostAttribute) : Attribute
{
    public Type HostAttribute { get; } = hostAttribute;

    public string? Model { get; set; }

    public string? Method { get; set; }
}
