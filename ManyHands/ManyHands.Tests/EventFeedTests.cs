using ManyHands.Core;
using ManyHands.Data;

namespace ManyHands.Tests;

/// <summary>
/// The events in the RSS feed and the sitemap: what the events list shows,
/// and nothing it does not. The feed's format is Website.Tests' (FeedTests).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class EventFeedTests(DatabaseFixture db) : IAsyncLifetime
{
    private PortalFactory _portal = null!;

    public Task InitializeAsync()
    {
        _portal = new PortalFactory(db.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _portal.DisposeAsync();

    private ActivityRepository Activities => new(db.DataSource);

    [Fact]
    public async Task The_feed_has_published_events_still_to_come_and_nothing_else()
    {
        var coming = await TestData.ActivityAsync(db.DataSource, $"Coming {Guid.NewGuid():N}");
        var ongoing = await TestData.ActivityAsync(db.DataSource, $"Ongoing {Guid.NewGuid():N}", startsInHours: null);
        var draft = await TestData.ActivityAsync(db.DataSource, $"Draft {Guid.NewGuid():N}", published: false);
        var over = await TestData.ActivityAsync(db.DataSource, $"Over {Guid.NewGuid():N}", startsInHours: -5);

        var ids = (await Activities.GetFeedAsync(limit: 1000)).Select(item => item.Id).ToList();

        Assert.Contains(coming, ids);
        Assert.Contains(ongoing, ids);
        Assert.DoesNotContain(draft, ids);
        Assert.DoesNotContain(over, ids);
    }

    [Fact]
    public async Task The_newest_published_comes_first()
    {
        var older = await TestData.ActivityAsync(db.DataSource, $"Older {Guid.NewGuid():N}");
        var newer = await TestData.ActivityAsync(db.DataSource, $"Newer {Guid.NewGuid():N}");

        var ids = (await Activities.GetFeedAsync(limit: 1000)).Select(item => item.Id).ToList();

        Assert.True(ids.IndexOf(newer) < ids.IndexOf(older));
    }

    [Fact]
    public async Task A_published_event_is_in_the_feed_and_the_sitemap_at_its_address()
    {
        var title = $"Feed {Guid.NewGuid():N}";
        var path = await TestData.PathAsync(db.DataSource, await TestData.ActivityAsync(db.DataSource, title));
        var draftPath = await TestData.PathAsync(db.DataSource,
            await TestData.ActivityAsync(db.DataSource, $"Unseen {Guid.NewGuid():N}", published: false));
        var browser = _portal.Browser();

        var rss = await browser.GetStringAsync("/rss.xml");
        var sitemap = await browser.GetStringAsync("/sitemap.xml");

        Assert.Contains($"<title>{title}</title>", rss);
        Assert.Contains($"<link>https://phillypause.org{path}</link>", rss);
        Assert.Contains($"<loc>https://phillypause.org{path}</loc>", sitemap);
        Assert.DoesNotContain(draftPath, rss);
        Assert.DoesNotContain(draftPath, sitemap);
    }
}
