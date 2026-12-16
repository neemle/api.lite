namespace Neemle.ApiLite.Validation;

/// <summary>
/// Names a static method written in source. The build finds it on the type that declares the member, or on the type
/// given as the first argument. The method takes the member's value (the value inside an Optional or a Clearable) and
/// is either <c>static bool M(T)</c> or <c>static string? M(T)</c>. A <c>string?</c> method owns the message, so
/// ErrorMessage is not allowed with it. A method that cannot be resolved is reported as APILITE044. The generated
/// validator calls the method as a direct static call, once for each evaluation, on a value that is present: every
/// plain member, <c>null</c> included, the value inside an Optional when it is present and not <c>null</c>, and the
/// value inside a Clearable when it is set. A <c>bool</c> method that returns <c>false</c> refuses the request with the
/// message of the rule, and a <c>string?</c> method that returns a text refuses it with that text. A method written by
/// another source generator is not seen: declare it in source.
/// </summary>
/// <remarks>
/// An exception the method throws is not caught: it reaches the host's own error handling, as an exception of the
/// action would, and the validator never turns it into a valid value. In the Production environment the host's answer
/// carries neither its message nor its stack; the developer exception page of the Development environment shows it.
/// The rule that messages never interpolate request values binds the messages the library generates and the templates
/// of ErrorMessage. The text a <c>string?</c> method returns is trusted application text, written into the refusal
/// as it is (and escaped like every other message): the library cannot prove it is free of request data, so returning
/// request data discloses it. The bool form is the recommended one.
/// </remarks>
[System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter, AllowMultiple = true)]
public sealed class CheckAttribute : System.Attribute
{
    public CheckAttribute(string method) { }

    public CheckAttribute(System.Type holder, string method) { }

    public string? ErrorMessage { get; set; }

    public string? Code { get; set; }
}
