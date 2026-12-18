using System.Globalization;
using System.Net;
using System.Text;
using ManyHands.Core;
using Website.Portal.Volunteer;

namespace Website.Portal.Feeds;

/// <summary>
/// <c>/rss.xml</c>: PhillyPause's events as RSS 2.0, newest published first,
/// each linking to its page, where the reader signs up. The site has no news
/// of its own, so the events are what a feed carries. With ManyHands off the
/// feed is valid and empty.
/// </summary>
public static class EventsFeed
{
    public const string Path = "/rss.xml";

    public const string Title = "PhillyPause events";

    private const string Atom = "http://www.w3.org/2005/Atom";

    public static string Build(IReadOnlyList<ActivityFeedItem> events) => PublicSite.WriteXml(xml =>
    {
        xml.WriteStartElement("rss");
        xml.WriteAttributeString("version", "2.0");
        xml.WriteAttributeString("xmlns", "atom", null, Atom);

        xml.WriteStartElement("channel");
        xml.WriteElementString("title", Title);
        xml.WriteElementString("link", PublicSite.Url("/"));
        xml.WriteElementString("description",
            "What PhillyPause is doing next, in and around Philadelphia. Each event links to its page, where you can sign up.");
        xml.WriteElementString("language", "en-us");

        // Feed readers and validators look for the feed's own address.
        xml.WriteStartElement("atom", "link", Atom);
        xml.WriteAttributeString("href", PublicSite.Url(Path));
        xml.WriteAttributeString("rel", "self");
        xml.WriteAttributeString("type", "application/rss+xml");
        xml.WriteEndElement();

        if (events.Count > 0)
            xml.WriteElementString("lastBuildDate", RfcDate(events.Max(e => e.PublishedAt)));

        foreach (var e in events)
        {
            // The address is frozen from the first publish (0004), so it is
            // the item's permanent identity as well as its link.
            var link = PublicSite.Url(ManyHandsPaths.Activity(e.Slug));

            xml.WriteStartElement("item");
            xml.WriteElementString("title", e.Title);
            xml.WriteElementString("link", link);
            xml.WriteStartElement("guid");
            xml.WriteAttributeString("isPermaLink", "true");
            xml.WriteString(link);
            xml.WriteEndElement();
            xml.WriteElementString("pubDate", RfcDate(e.PublishedAt));
            xml.WriteElementString("description", Summary(e));
            xml.WriteEndElement();
        }

        xml.WriteEndElement();
        xml.WriteEndElement();
    });

    /// <summary>
    /// When and where, then the description, as HTML a feed reader shows.
    /// An organizer typed every word of it, so all of it is encoded: none of
    /// it is markup.
    /// </summary>
    internal static string Summary(ActivityFeedItem e)
    {
        var html = new StringBuilder()
            .Append("<p>")
            .Append(WebUtility.HtmlEncode($"{Show.When(e.StartsAt)} · {Show.Where(e.Location)}"))
            .Append("</p>");
        foreach (var paragraph in Show.Paragraphs(e.Description))
            html.Append("<p>").Append(WebUtility.HtmlEncode(paragraph)).Append("</p>");
        return html.ToString();
    }

    /// <summary>RFC 822, as RSS 2.0 requires: "Fri, 18 Dec 2026 00:13:33 GMT".</summary>
    private static string RfcDate(DateTimeOffset instant) =>
        instant.ToUniversalTime().ToString("r", CultureInfo.InvariantCulture);

    public static IEndpointRouteBuilder MapEventsFeed(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(Path, async (HttpContext http, CancellationToken ct) =>
        {
            // An empty feed would tell a reader there is nothing on; better
            // to say this is a bad moment and let it come back.
            // With a body, so the status-code pages leave it alone rather than
            // render "page not found" in its place.
            if (await PublicSite.EventsAsync(http, ct) is not { } events)
            {
                http.Response.Headers.RetryAfter = "600";
                return Results.Text("The events are unavailable for a moment.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            // Fifteen minutes, as the calendar feed: a new event shows up soon
            // without inviting a poll every minute.
            http.Response.Headers.CacheControl = "public, max-age=900";
            return Results.Text(Build(events), "application/rss+xml; charset=utf-8");
        });
        return endpoints;
    }
}
