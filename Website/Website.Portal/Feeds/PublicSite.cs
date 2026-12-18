using System.Text;
using System.Xml;
using ManyHands.Core;
using ManyHands.Data;

namespace Website.Portal.Feeds;

/// <summary>
/// What the sitemap and the RSS feed share: the site's own address, and the
/// published events, which only ManyHands knows.
/// </summary>
public static class PublicSite
{
    /// <summary>
    /// Always the live site, wherever this runs: a sitemap or a feed names
    /// the canonical page, never the host that happened to answer.
    /// </summary>
    public const string Origin = "https://phillypause.org";

    public static string Url(string path) => Origin + (path.StartsWith('/') ? path : "/" + path);

    /// <summary>
    /// The published events, newest first: none when ManyHands is off, and
    /// null when its database cannot be reached, so the caller can say so
    /// rather than claim there are no events.
    /// </summary>
    public static async Task<IReadOnlyList<ActivityFeedItem>?> EventsAsync(HttpContext http, CancellationToken ct)
    {
        if (http.RequestServices.GetService<ActivityRepository>() is not { } activities) return [];

        try
        {
            return await activities.GetFeedAsync(ct: ct);
        }
        catch (Exception e) when (e is Npgsql.NpgsqlException or TimeoutException)
        {
            http.RequestServices.GetRequiredService<ILoggerFactory>()
                .CreateLogger(typeof(PublicSite))
                .LogWarning(e, "The events are left out of {Path}: the database is unreachable", http.Request.Path.Value);
            return null;
        }
    }

    /// <summary>XML in UTF-8, as the declaration says; a StringWriter would declare UTF-16.</summary>
    internal static string WriteXml(Action<XmlWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) }))
        {
            write(writer);
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
