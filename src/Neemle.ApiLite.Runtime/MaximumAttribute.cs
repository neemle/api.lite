namespace Neemle.ApiLite.Validation;

    // A body number is at most the bound (inclusive). Takes the types [Minimum] takes; a nullable member that is null
    // passes.
    [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
    public sealed class MaximumAttribute : System.Attribute
    {
        public MaximumAttribute(long maximum) { }

        public MaximumAttribute(double maximum) { }

        public string? ErrorMessage { get; set; }

        public string? Code { get; set; }
    }
