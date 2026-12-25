namespace Neemle.ApiLite;

    [System.AttributeUsage(System.AttributeTargets.Class | System.AttributeTargets.Method)]
    public sealed class AuthorizeAttribute : System.Attribute
    {
        // The providers, by Name, that may authenticate the caller, written "a,b" and matched as written: nothing is
        // trimmed or case-folded. Null is every provider of the surface. A method's value replaces the class's.
        public string? Scheme { get; set; }
    }
