namespace Neemle.ApiLite.Validation;

    [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
    public sealed class MaxLengthAttribute : System.Attribute { public MaxLengthAttribute(int length) { } }
