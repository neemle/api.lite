namespace Neemle.ApiLite.Validation;

    [System.AttributeUsage(System.AttributeTargets.Property | System.AttributeTargets.Parameter)]
    public sealed class EmailAttribute : System.Attribute
    {
        public string? ErrorMessage { get; set; }

        public string? Code { get; set; }
    }
