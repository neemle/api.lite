namespace Neemle.ApiLite.Validation;

/// <summary>
/// Names a static method written in source. The build finds it on the type that declares the member, or on the type
/// given as the first argument. The method takes the member's value (the value inside an Optional or a Clearable) and
/// is either <c>static bool M(T)</c> or <c>static string? M(T)</c>. A <c>string?</c> method owns the message, so
/// ErrorMessage is not allowed with it. A method that cannot be resolved is reported as APILITE044. Today the build
/// only resolves the method: the generated validator does not call it yet, and the call that checks a request with it
/// arrives with a later change. A method written by another source generator is not seen: declare it in source.
/// </summary>
/// <remarks>
/// The rule that messages never interpolate request values binds the messages the library generates and the templates
/// of ErrorMessage. The text a <c>string?</c> method returns is trusted application text: the library cannot prove it
/// is free of request data, so returning request data discloses it. The bool form is the recommended one.
/// </remarks>
[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter, AllowMultiple = true)]
public sealed class CheckAttribute : System.Attribute
{
    public CheckAttribute(string method) { }

    public CheckAttribute(System.Type holder, string method) { }

    public string? ErrorMessage { get; set; }

    public string? Code { get; set; }
}
