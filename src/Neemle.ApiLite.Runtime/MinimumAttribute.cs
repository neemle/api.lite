namespace Neemle.ApiLite.Validation;

    // A body number is at least the bound, or above it when Exclusive is true. Takes byte, sbyte, short, ushort, int, uint,
    // long, ulong, float, double and decimal, and the nullable of each; a nullable member that is null passes
    // ([Required] refuses it).
    [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
    public sealed class MinimumAttribute : System.Attribute
    {
        public MinimumAttribute(long minimum) { }

        public MinimumAttribute(double minimum) { }

        // True when the bound itself is refused: the number must be greater than the bound, not at least it. The default
        // text then reads "{Name} must be greater than {Min}"; ErrorMessage still overrides it.
        public bool Exclusive { get; set; }

        public string? ErrorMessage { get; set; }

        public string? Code { get; set; }
    }
