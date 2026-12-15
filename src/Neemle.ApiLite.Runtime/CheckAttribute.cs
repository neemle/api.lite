namespace Neemle.ApiLite.Validation;

/// <summary>
/// Checks a body member with a static method written in source. The method is named with nameof(...) or a string and
/// found on the type that declares the member, or on the type given as the first argument. It takes the member's value
/// (the value inside an Optional or a Clearable) and is either <c>static bool M(T)</c>, which refuses the request when it
/// returns false and then uses ErrorMessage or "{Name} is not valid", or <c>static string? M(T)</c>, which refuses the
/// request with the text it returns and owns the message, so ErrorMessage is not allowed with it. A method written by
/// another source generator is not seen: declare it in source.
/// </summary>
/// <remarks>
/// The rule that messages never interpolate request values binds the messages the library generates and the templates of
/// ErrorMessage. The text a <c>string?</c> method returns is trusted application text: the library cannot prove it is
/// free of request data and emits it verbatim, JSON-escaped, so returning request data discloses it. The bool form is the
/// recommended one.
/// </remarks>
[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter, AllowMultiple = true)]
public sealed class CheckAttribute : System.Attribute
{
    public CheckAttribute(string method) { }

    public CheckAttribute(System.Type holder, string method) { }

    public string? ErrorMessage { get; set; }

    public string? Code { get; set; }
}
