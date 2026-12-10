namespace Neemle.ApiLite.Validation;

    // A body number is at most the bound, or below it when Exclusive is true. Takes the types [Minimum] takes; a
    // nullable member that is null passes.
    [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
    public sealed class MaximumAttribute : System.Attribute
    {
        public MaximumAttribute(long maximum) { }

        public MaximumAttribute(double maximum) { }

        // True when the bound itself is refused: the number must be less than the bound, not at most it. The default
        // text then reads "{Name} must be less than {Max}"; ErrorMessage still overrides it.
        public bool Exclusive { get; set; }

        public string? ErrorMessage { get; set; }

        public string? Code { get; set; }
    }
