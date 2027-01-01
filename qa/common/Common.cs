namespace Neemle.ApiLite
{
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class GrpcAttribute(string? method = null) : Attribute;

    [AttributeUsage(AttributeTargets.Method)]
    public sealed class SoapAttribute(string? operation = null) : Attribute;

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class GrpcServiceAttribute(string? package = null, string? name = null) : Attribute;

    [AttributeUsage(AttributeTargets.Class)]
    public sealed class SoapServiceAttribute(string? @namespace = null, string? name = null) : Attribute;
}
