namespace Neemle.ApiLite.Declarations;

[AttributeUsage(AttributeTargets.Assembly)]
public sealed class ApiLiteFactsAttribute(Type facts) : Attribute
{
    public Type Facts { get; } = facts;
}
