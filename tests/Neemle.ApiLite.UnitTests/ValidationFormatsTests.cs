using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationFormatsTests
{
    private const int UrlPrefix = 13;

    private static string Times(string unit, int count) => string.Concat(Enumerable.Repeat(unit, count));

    private static string Labels(string unit, params int[] lengths) =>
        string.Join(".", lengths.Select(length => Times(unit, length)));

    private static string UrlOfLength(int length) => "http://x.com/" + Times("a", length - UrlPrefix);

    public static readonly TheoryData<string> Emails = new()
    {
        "user@example.com",
        "a@b.c",
        "First.Last+tag@sub.example.co.uk",
        "o'brien@example.ie",
        "user@xn--80ak6aa92e.com",
        "іван@example.com",
        "іван@пошта.укр",
        "a@пошта.укр",
        "用户@例子.广告",
        "Jos\u00e9@caf\u00e9.fr",
        "Jose\u0301@cafe\u0301.fr",
        "!#$%&'*+-/=?^_`{|}~@x.com",
        "a\u200cb\u200d@x\u200cy\u200dz.com",
        "a@x\u00b7y.com",
        "a@x\u0903y\u20dd.com",
        "a@" + Times("\U0001d538", 32) + ".com",
        Times("я", 32) + "@x.com",
        Times("a", 64) + "@x.com",
        "a@" + Times("b", 63) + ".com",
        Times("a", 64) + "@" + Labels("b", 63, 63, 61),
        "aa@" + Labels("я", 63, 60) + ".com",
    };

    public static readonly TheoryData<string?> NotEmails = new()
    {
        null,
        "",
        "   ",
        "abc",
        "a@b",
        "іван@пошта",
        "@x.com",
        "user@",
        "a@@b.com",
        ".a@x.com",
        "a.@x.com",
        "a..b@x.com",
        "a b@x.com",
        " a@x.com",
        "a@x.com ",
        "a\u00a0b@x.com",
        "a\u0085@x.com",
        "a\u2028@x.com",
        "a\u2029@x.com",
        "a\ue000@x.com",
        "a\u0378@x.com",
        "\"john doe\"@x.com",
        "Name <a@x.com>",
        "a@[192.168.0.1]",
        "a@192.168.0.1",
        "a@x.123",
        "a@-x.com",
        "a@x-.com",
        "a@\u0301x.com",
        "a@x_y.com",
        "a@x.com.",
        "a@x..com",
        "a@☃.com",
        "a\u200e@x.com",
        "a\uff20x.com",
        "a@x\u3002com",
        Times("я", 33) + "@x.com",
        Times("a", 65) + "@x.com",
        "a@" + Times("b", 64) + ".com",
        Times("a", 64) + "@" + Labels("b", 63, 63, 62),
        "aaa@" + Labels("я", 63, 60) + ".com",
        "a@" + Labels("я", 63, 62) + ".com",
    };

    public static readonly TheoryData<string> Urls = new()
    {
        "http://example.com",
        "HTTPS://EXAMPLE.COM/p?q=1#f",
        "http://localhost:8080/health",
        "http://127.0.0.1",
        "http://0.0.0.0:1",
        "http://255.255.255.255",
        "http://[::1]:5000/",
        "http://[2001:db8::1]",
        "http://[::ffff:1.2.3.4]",
        "http://пошта.укр",
        "https://例え.jp/パス",
        "https://example.com/?to=a@b.com",
        "http://example.com:65535",
        "http://x.com?q",
        "http://x.com#f",
        "http://x.com/a\u200db",
        "http://" + Labels("a", 63, 63, 63, 61),
        UrlOfLength(2048),
    };

    public static readonly TheoryData<string?> NotUrls = new()
    {
        null,
        "",
        "   ",
        "example.com",
        "//example.com",
        "ftp://x.com",
        "javascript:alert(1)",
        "http://",
        "http:/x.com",
        "http\u017f://x.com",
        "http://u:p@x.com",
        "http://x.com@evil.com",
        "http://exa mple.com",
        "http://x.com\\@evil.com",
        "http://x.com/<a",
        "http://x.com/a>",
        "http://x.com/\"",
        "http://x.com/a\u0001",
        "http://x.com/a\u00a0",
        "http://x.com/a\u200e",
        "http://x.com/a\u00ad",
        "http://-a.com",
        "http://a-.com",
        "http://a..com",
        "http://x.com.",
        "http://999.1.1.1",
        "http://1.2.3",
        "http://1.2.3.256",
        "http://01.2.3.4",
        "http://[127.0.0.1]",
        "http://[1:2]",
        "http://[::\u00e9]",
        "http://-a.com:80",
        "http://[::1",
        "http://[::1]x",
        "http://[::g]",
        "http://[fe80::1%25eth0]",
        "http://x.com:",
        "http://x.com:0",
        "http://example.com:65536",
        "http://example.com:80a",
        "http://" + Labels("a", 63, 63, 63, 62),
        "http://" + Times("a", 64) + ".com",
        UrlOfLength(2049),
    };

    [Theory(DisplayName = "[UC-025] [APIL-204 AC1] an address of the stated form is an email")]
    [MemberData(nameof(Emails))]
    public void An_address_is_accepted(string value) => Assert.True(ValidationFormats.IsEmail(value));

    [Theory(DisplayName = "[SEC][UC-025] [APIL-204 AC1] anything else is no email, one past each limit included")]
    [MemberData(nameof(NotEmails))]
    public void Anything_else_is_no_email(string? value) => Assert.False(ValidationFormats.IsEmail(value));

    [Theory(DisplayName = "[UC-025] [APIL-204 AC1] an http or https address of the stated form is a URL")]
    [MemberData(nameof(Urls))]
    public void A_url_is_accepted(string value) => Assert.True(ValidationFormats.IsUrl(value));

    [Theory(DisplayName = "[SEC][UC-025] [APIL-204 AC1] anything else is no URL, one past each limit included")]
    [MemberData(nameof(NotUrls))]
    public void Anything_else_is_no_url(string? value) => Assert.False(ValidationFormats.IsUrl(value));

    [Fact(DisplayName = "[SEC][UC-025] [APIL-204 AC1] a surrogate without its pair is refused wherever it stands")]
    public void An_unpaired_surrogate_is_refused()
    {
        var high = ((char)0xd800).ToString();
        var low = ((char)0xdc00).ToString();

        string[] emails = [high + "a@x.com", "a" + low + "@x.com", "a@x" + high + ".com", "a@x.com" + high];
        string[] urls = ["http://x" + high + ".com", "http://x.com/" + low, "http://x.com/" + high];

        Assert.All(emails, value => Assert.False(ValidationFormats.IsEmail(value)));
        Assert.All(urls, value => Assert.False(ValidationFormats.IsUrl(value)));
    }

    [Fact(DisplayName = "[SEC][UC-025] [APIL-204 AC2] a value of thirty million characters is refused by both")]
    public void A_huge_value_is_refused()
    {
        var value = "http://x.com/a@b.c" + Times("a", 30_000_000);

        Assert.False(ValidationFormats.IsEmail(value));
        Assert.False(ValidationFormats.IsUrl(value));
    }
}
