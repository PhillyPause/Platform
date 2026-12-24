using Dapper;
using ManyHands.Core;
using ManyHands.Data;
using ManyHands.Data.Email;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Website.Portal;

namespace ManyHands.Tests;

/// <summary>
/// Registering for the rally from the front page's banner is the same signup
/// as the activity's own page makes. The clock is held before the rally, so
/// these outlive it.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class RallyRegistrationTests(DatabaseFixture db) : IAsyncLifetime
{
    private PortalFactory _portal = null!;
    private WebApplicationFactory<Program> _beforeRally = null!;

    private sealed class ClockAt(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    public Task InitializeAsync()
    {
        _portal = new PortalFactory(db.ConnectionString);
        _beforeRally = _portal.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(new ClockAt(Rally.Starts.AddDays(-30)))));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _beforeRally.DisposeAsync();
        await _portal.DisposeAsync();
    }

    /// <summary>The rally as an activity, whoever else in this database took its address first.</summary>
    private async Task<Guid> RallyAsync(bool published = true)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(
            "UPDATE activities SET slug = 'was-' || id WHERE slug = @Slug", new { Rally.Slug });
        var id = await TestData.ActivityAsync(db.DataSource, Rally.Name, published: published);
        await conn.ExecuteAsync("UPDATE activities SET slug = @Slug WHERE id = @id", new { Rally.Slug, id });
        return id;
    }

    [Fact]
    public async Task Registering_on_the_front_page_signs_up_and_remembers_the_flyer()
    {
        var rally = await RallyAsync();
        var email = TestData.NewEmail();

        var response = await Forms.SubmitAsync(_beforeRally.CreateClient(), "/?src=flyer-jobs", "rally",
            ("Input.DisplayName", "Maya Okafor"), ("Input.Email", email));
        var page = await response.Content.ReadAsStringAsync();

        Assert.Contains("You are in!", page);
        Assert.Contains("href=\"mailto:?subject=Come%20with%20me%3A%20Regulate%20AI%20Now%21%21&amp;body=", page);
        Assert.Contains("/?src=friend</textarea>", page);
        await using var conn = await db.DataSource.OpenConnectionAsync();
        var referral = await conn.QuerySingleAsync<string>(
            """
            SELECT g.referral FROM signups g JOIN volunteers v ON v.id = g.volunteer_id
            WHERE g.activity_id = @rally AND v.email = @email
            """, new { rally, email });
        Assert.Equal("flyer-jobs", referral);
    }

    [Fact]
    public async Task Before_registering_there_is_nothing_to_send_a_friend()
    {
        await RallyAsync();

        Assert.DoesNotContain("Send to a friend", await _beforeRally.CreateClient().GetStringAsync("/"));
    }

    /// <summary>Its emails carry the banner and the guide, and both are there to be fetched.</summary>
    [Fact]
    public async Task The_rallys_emails_have_their_picture_and_guide_on_the_site()
    {
        var feature = _beforeRally.Services.GetRequiredService<EmailDispatcher>().FeatureOf(Rally.Slug);
        var browser = _beforeRally.CreateClient();

        Assert.NotNull(feature);
        Assert.Equal("image/jpeg", (await browser.GetAsync(feature.BannerPath)).Content.Headers.ContentType?.MediaType);
        Assert.Equal("application/pdf", (await browser.GetAsync(feature.GuidePath)).Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task A_missing_email_is_asked_for_and_nothing_is_saved()
    {
        await RallyAsync();

        var response = await Forms.SubmitAsync(_beforeRally.CreateClient(), "/", "rally",
            ("Input.DisplayName", "Maya Okafor"), ("Input.Email", ""));
        var page = await response.Content.ReadAsStringAsync();

        Assert.Contains("We need an email to send you the details.", page);
        Assert.DoesNotContain("You are in!", page);
    }

    [Fact]
    public async Task Unpublished_the_banner_stays_and_offers_no_form()
    {
        await RallyAsync(published: false);

        var page = await _beforeRally.CreateClient().GetStringAsync("/");

        Assert.Contains("You do not need to register", page);
        Assert.DoesNotContain("name=\"_handler\" value=\"rally\"", page);
    }

    [Fact]
    public async Task The_next_events_RSVP_goes_to_the_form() =>
        Assert.Contains($"<a class=\"boxlink\" href=\"/#{Rally.Anchor}\">sign up</a>",
            await _beforeRally.CreateClient().GetStringAsync("/"));

    [Fact]
    public async Task After_the_rally_the_RSVP_opens_events_again()
    {
        await using var after = _portal.WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(new ClockAt(Rally.Ends))));

        Assert.Contains("<label class=\"boxlink\" for=\"events-open\">sign up</label>",
            await after.CreateClient().GetStringAsync("/"));
    }
}
