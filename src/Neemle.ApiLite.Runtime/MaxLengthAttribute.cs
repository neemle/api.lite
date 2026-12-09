namespace Neemle.ApiLite.Validation;

    [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
    public sealed class MaxLengthAttribute : System.Attribute
    {
        public MaxLengthAttribute(int length) { }

        public string? ErrorMessage { get; set; }

        public string? Code { get; set; }
    }
