using Neemle.ApiLite.Validation;

namespace PhoneDemo;

public sealed record NewContact(
    [property: Required]
    [property: Check(typeof(PhoneRules), nameof(PhoneRules.IsPhone), Code = "phone",
        ErrorMessage = "{Name} must be a valid phone number, for example +380 44 123 45 67")]
    string Phone);
