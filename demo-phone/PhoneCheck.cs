using System.Net;
using System.Text;
using System.Text.Json;

namespace PhoneDemo;

public static class PhoneCheck
{
    private const string Route = "/api/v1/contacts";

    private const string Refusal =
        """{"error":"Phone must be a valid phone number, for example +380 44 123 45 67"}""";

    private static readonly string[] Accepted = ["+380 (44) 123-45-67", "(044) 123-45-67", "+1 (202) 555-0123"];

    private static readonly string[] Refused = ["+380 44 123", "+380001234567", "abc +380441234567"];

    public static async Task<bool> RunAsync(string baseUrl)
    {
        using var http = new HttpClient { BaseAddress = new Uri(baseUrl) };
        var ok = true;
        foreach (var phone in Accepted) ok &= await RowAsync(http, phone, true);
        foreach (var phone in Refused) ok &= await RowAsync(http, phone, false);
        return ok;
    }

    private static async Task<bool> RowAsync(HttpClient http, string phone, bool accepted)
    {
        using var body = new StringContent($$"""{"phone":"{{phone}}"}""", Encoding.UTF8, "application/json");
        using var answer = await http.PostAsync(Route, body);
        var text = await answer.Content.ReadAsStringAsync();
        var passed = accepted
            ? answer.StatusCode == HttpStatusCode.OK && Echoed(text) == phone
            : answer.StatusCode == HttpStatusCode.BadRequest && text == Refusal;
        Console.WriteLine($"{phone} -> {(int)answer.StatusCode} {text}{(passed ? "" : " FAILED")}");
        return passed;
    }

    private static string? Echoed(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.GetProperty("phone").GetString();
    }
}
