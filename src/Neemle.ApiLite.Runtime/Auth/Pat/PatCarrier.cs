using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Neemle.ApiLite;

internal static class PatCarrier
{
    internal const string QueryName = "access_token";

    private const string Scheme = "Bearer";

    internal static PatPresented Read(HttpRequest request, PatOptions options)
    {
        var header = Header(request, options);
        return options.AllowQueryToken
            ? Combine(header, OfValues(request.Query[QueryName], options, bearer: false))
            : header;
    }

    private static PatPresented Header(HttpRequest request, PatOptions options) => options.HeaderName is null
        ? OfValues(request.Headers.Authorization, options, bearer: true)
        : OfValues(request.Headers[options.HeaderName], options, bearer: false);

    private static PatPresented Combine(PatPresented header, PatPresented query)
    {
        if (Absent(header))
        {
            return query;
        }

        return Absent(query) ? header : PatPresented.Refused;
    }

    private static bool Absent(PatPresented presented) => presented.Answer?.Kind == AuthResultKind.Anonymous;

    private static PatPresented OfValues(StringValues values, PatOptions options, bool bearer)
    {
        if (values.Count == 0)
        {
            return PatPresented.Anonymous;
        }

        if (values.Count > 1)
        {
            return PatPresented.Refused;
        }

        var value = values.ToString();
        return bearer ? Bearer(value, options) : Owned(value, options);
    }

    private static PatPresented Bearer(string value, PatOptions options)
    {
        var space = value.IndexOf(' ');
        var scheme = space < 0 ? value : value[..space];
        if (!scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            return PatPresented.Anonymous;
        }

        return Owned(space < 0 ? string.Empty : value[space..].TrimStart(' '), options);
    }

    private static PatPresented Owned(string token, PatOptions options)
    {
        if (options.Prefix is { } prefix)
        {
            return token.StartsWith(prefix, StringComparison.Ordinal) ? PatPresented.Of(token) : PatPresented.Anonymous;
        }

        return token.Length == 0 ? PatPresented.Refused : PatPresented.Of(token);
    }
}
