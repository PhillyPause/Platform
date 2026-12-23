using System.Globalization;
using ManyHands.Core;
using Website.Content;
using Website.Portal.Act;

namespace Website.Portal.Feeds;

/// <summary>
/// <c>/sitemap.xml</c>: every page a search engine should know about. Pages
/// that belong to one reader or one search (<c>/act/yours</c>, the writing
/// and calling pages, anything under <c>/volunteer</c> or <c>/team</c>) are
/// noindex and are left out, as are the front page's dialogs, which are the
/// front page.
/// </summary>
public static class Sitemap
{
    public const string Path = "/sitemap.xml";

    private const string Namespace = "http://www.sitemaps.org/schemas/sitemap/0.9";

    /// <summary>One page, with the date it last changed when its frontmatter says.</summary>
    public sealed record Entry(string Path, DateOnly? LastModified = null);

    /// <summary>The pages that need no database: the front page, the action centre, and the Markdown pages.</summary>
    public static IEnumerable<Entry> Pages(ContentStore content, OfficialsStore officials, DateOnly today)
    {
        yield return new("/");
        yield return new(ActPaths.Start);
        yield return new(ActPaths.Find);
        yield return new(ActPaths.Directory);

        // Only those in office: a former official's page still answers, for
        // old links, but is not one to send a reader to.
        foreach (var official in officials.Current(today))
            yield return new($"{ActPaths.Directory}/{Uri.EscapeDataString(official.Key)}");

        foreach (var page in content.All.OrderBy(page => page.Slug, StringComparer.Ordinal))
            yield return new("/" + page.Slug, page.Updated);

        yield return new("/license");
    }

    /// <summary>The published events, at their readable addresses.</summary>
    public static IEnumerable<Entry> Events(IEnumerable<ActivityFeedItem> events) =>
        events.Select(e => new Entry(ManyHandsPaths.Activity(e.Slug)));

    public static string Build(IEnumerable<Entry> entries) => PublicSite.WriteXml(xml =>
    {
        xml.WriteStartElement("urlset", Namespace);
        foreach (var entry in entries.DistinctBy(entry => entry.Path, StringComparer.OrdinalIgnoreCase))
        {
            xml.WriteStartElement("url", Namespace);
            xml.WriteElementString("loc", Namespace, PublicSite.Url(entry.Path));
            if (entry.LastModified is DateOnly changed)
                xml.WriteElementString("lastmod", Namespace, changed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    });

    public static IEndpointRouteBuilder MapSitemap(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Path, async (
            HttpContext http, ContentStore content, OfficialsStore officials, TimeProvider clock, CancellationToken ct) =>
        {
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

            // Unreachable, the events are left out and the pages still listed:
            // a crawler that misses an event this hour finds it the next.
            var events = await PublicSite.EventsAsync(http, ct) ?? [];

            http.Response.Headers.CacheControl = "public, max-age=3600";
            return TypedResults.Text(Build(Pages(content, officials, today).Concat(Events(events))), "application/xml; charset=utf-8");
        });
        return endpoints;
    }
}
