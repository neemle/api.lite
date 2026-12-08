namespace Neemle.ApiLite.Declarations;

[AttributeUsage(AttributeTargets.Assembly)]
public sealed class ApiLiteDenialAuditAttribute(Type service, string method) : Attribute
{
    public Type Service { get; } = service;

    public string Method { get; } = method;
}
