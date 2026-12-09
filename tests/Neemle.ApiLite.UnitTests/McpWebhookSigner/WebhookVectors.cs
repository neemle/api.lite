using System.Text;

namespace Neemle.ApiLite.Tests;

internal static class WebhookVectors
{
    internal const string HexKey = "80ff7f00c3288a9e0f1e2d3c4b5a69788796a5b4c3d2e1f0";
    internal const string BinarySecret = "whsec_gP9/AMMoip4PHi08S1ppeIeWpbTD0uHw";
    internal const string Id = "msg_2KWPBgLlAfxdpx2AI54pPJ85f4W";
    internal const long Timestamp = 1674087231;
    internal const string SubscriptionId = "sub_0123456789abcdef";
    internal const string OpensslCommand =
        "printf '%s' \"$id.$ts.$body\" | openssl dgst -sha256 -mac HMAC -macopt hexkey:" + HexKey + " -binary | base64";

    internal const string AsciiBody =
        "{\"type\":\"contact.created\",\"data\":{\"id\":\"1f81eb52-5198-4599-803e-771906343485\"}}";
    internal const string AsciiSignature = "v1,feYiphtTWRW+HdKOGF5SnLYF8w3w/1FUOM1BPBlNrgk=";
    internal const string AsciiNextSecondSignature = "v1,nskb4wEd7rftwyBu+RvdsOK6XXPfgMAhTi7PFbde4fM=";
    internal const string NonAsciiNewlineSignature = "v1,M682ftzLcv6P3Vn0d9N9dFslnrsIcR1v94AFAtODw9Y=";
    internal const string NonUtf8Signature = "v1,dws/3X4jIEoQ7v2WyMHKQ3TWD6d4SElUz6612CRQWo8=";

    internal const string PublishedSecret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
    internal const string PublishedId = "msg_p5jXN8AQM9LWM0D4loKWxJek";
    internal const long PublishedTimestamp = 1614265330;
    internal const string PublishedBody = "{\"test\": 2432232314}";
    internal const string PublishedSignature = "v1,g0hM9SsE+OTPJTGt/tmIKtSyZlE3uFJELVlNIOLJ1OE=";

    internal static byte[] NonAsciiNewlineBody { get; } =
        Encoding.UTF8.GetBytes("{\"name\":\"Zoë 日本\"}\n{\"k\":1}");

    internal static byte[] NonUtf8Body { get; } = [0x7b, 0x22, 0xff, 0xfe, 0x80, 0x22, 0x7d];

    internal static byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);

    internal static string SecretOf(int keyBytes) => "whsec_" + Convert.ToBase64String(new byte[keyBytes]);
}
