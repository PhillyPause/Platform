namespace Website.Portal;

/// <summary>
/// /.well-known/security.txt (RFC 9116): where to report a vulnerability.
/// Served rather than kept as a file, so its Expires is always a year ahead
/// and never lapses unnoticed.
/// </summary>
public static class SecurityTxt
{
    public const string Path = "/.well-known/security.txt";

    public const string Contact = "mailto:support@phillypause.org?subject=Security%20report";

    public static string Build(DateTimeOffset now) =>
        $"""
        Contact: {Contact}
        Expires: {now.UtcDateTime.Date.AddDays(365):yyyy-MM-ddTHH:mm:ss.fffZ}
        Preferred-Languages: en
        Canonical: https://phillypause.org{Path}

        """;

    public static IEndpointRouteBuilder MapSecurityTxt(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Path, (TimeProvider clock) =>
            TypedResults.Text(Build(clock.GetUtcNow()), "text/plain; charset=utf-8"));
        return endpoints;
    }
}
