using System.Net;
using System.Xml.Linq;
using FluentAssertions;
using ManyHands.Core;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Website.Content;
using Website.Portal.Feeds;

namespace Website.Tests;

/// <summary>
/// The sitemap, the RSS feed and robots.txt, with ManyHands off: the pages a
/// search engine is pointed to, and a feed that is valid even with no events.
/// The events in both are ManyHands.Tests' (EventFeedTests).
/// </summary>
public class FeedTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string LiveHost = "https://phillypause.org";
    private static readonly XNamespace Sitemaps = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private static readonly XNamespace Atom = "http://www.w3.org/2005/Atom";

    private async Task<IReadOnlyList<string>> SitemapUrlsAsync()
    {
        var response = await factory.CreateClient().GetAsync(Sitemap.Path);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/xml");

        var xml = XDocument.Parse(await response.Content.ReadAsStringAsync());
        return xml.Root!.Elements(Sitemaps + "url").Select(url => (string)url.Element(Sitemaps + "loc")!).ToList();
    }

    [Fact]
    public async Task The_sitemap_lists_the_public_pages_at_the_live_address()
    {
        var official = factory.Services.GetRequiredService<OfficialsStore>()
            .Current(DateOnly.FromDateTime(DateTime.UtcNow)).First();

        var urls = await SitemapUrlsAsync();

        urls.Should().OnlyContain(url => url.StartsWith(LiveHost + "/", StringComparison.Ordinal))
            .And.OnlyHaveUniqueItems()
            .And.Contain([
                $"{LiveHost}/", $"{LiveHost}/act", $"{LiveHost}/act/learn", $"{LiveHost}/act/learn/calling",
                $"{LiveHost}/act/officials/{official.Key}", $"{LiveHost}/privacy", $"{LiveHost}/license"]);
    }

    [Fact]
    public async Task Every_page_in_the_sitemap_answers_and_may_be_indexed()
    {
        var client = factory.CreateClient();
        var failures = new List<string>();

        foreach (var url in await SitemapUrlsAsync())
        {
            var response = await client.GetAsync(url[LiveHost.Length..]);
            var html = await response.Content.ReadAsStringAsync();
            if (response.StatusCode != HttpStatusCode.OK || html.Contains("""<meta name="robots" content="noindex" />""", StringComparison.Ordinal))
                failures.Add($"{url}: {(int)response.StatusCode}");
        }

        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task The_feed_is_valid_RSS_and_empty_with_ManyHands_off()
    {
        var response = await factory.CreateClient().GetAsync(EventsFeed.Path);
        var rss = XDocument.Parse(await response.Content.ReadAsStringAsync()).Root!;
        var channel = rss.Element("channel")!;

        response.Content.Headers.ContentType!.MediaType.Should().Be("application/rss+xml");
        rss.Attribute("version")!.Value.Should().Be("2.0");
        channel.Element("title")!.Value.Should().Be(EventsFeed.Title);
        channel.Element(Atom + "link")!.Attribute("href")!.Value.Should().Be(LiveHost + EventsFeed.Path);
        channel.Elements("item").Should().BeEmpty();
    }

    [Fact]
    public async Task Every_page_points_a_feed_reader_to_the_feed()
    {
        // Decoded as a browser reads it: Blazor writes the + as &#x2B;.
        var html = WebUtility.HtmlDecode(await factory.CreateClient().GetStringAsync("/"));

        html.Should().Contain($"""<link rel="alternate" type="application/rss+xml" title="{EventsFeed.Title}" href="{EventsFeed.Path}" />""");
    }

    [Fact]
    public async Task Robots_txt_names_the_sitemap()
    {
        var robots = await factory.CreateClient().GetStringAsync("/robots.txt");

        robots.Should().Contain($"Sitemap: {LiveHost}{Sitemap.Path}");
    }

    [Fact]
    public void An_item_links_to_its_event_and_encodes_what_the_organizer_typed()
    {
        var published = new DateTimeOffset(2026, 12, 18, 0, 13, 33, TimeSpan.Zero);
        var item = new ActivityFeedItem(
            Guid.NewGuid(), "Tabling & talk", "tabling-and-talk", "<script>alert(1)</script>\n\nBring a friend.",
            "Clark Park", published.AddDays(3), published);

        var rss = XDocument.Parse(EventsFeed.Build([item])).Root!.Element("channel")!.Element("item")!;

        rss.Element("title")!.Value.Should().Be("Tabling & talk");
        rss.Element("link")!.Value.Should().Be($"{LiveHost}/events/tabling-and-talk");
        rss.Element("guid")!.Value.Should().Be($"{LiveHost}/events/tabling-and-talk");
        rss.Element("pubDate")!.Value.Should().Be("Fri, 18 Dec 2026 00:13:33 GMT");
        rss.Element("description")!.Value.Should()
            .Contain("Clark Park")
            .And.Contain("<p>&lt;script&gt;alert(1)&lt;/script&gt;</p><p>Bring a friend.</p>")
            .And.NotContain("<script>");
    }
}
