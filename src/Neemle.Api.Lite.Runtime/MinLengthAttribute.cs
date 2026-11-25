namespace Neemle.Api.Lite.Validation;

    [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
    public sealed class MinLengthAttribute : System.Attribute { public MinLengthAttribute(int length) { } }
