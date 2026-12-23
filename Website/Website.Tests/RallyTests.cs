using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Website.Portal;

namespace Website.Tests;

/// <summary>
/// The front page leads with the rally until it ends, and then goes back to
/// how it was without anyone touching it. ManyHands is off here: registering
/// is ManyHands.Tests' (RallyRegistrationTests).
/// </summary>
public class RallyTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Banner = "class=\"rally\"";
    private const string PhoneBar = "class=\"rallybar\"";
    private const string Tab = "navrally";
    private const string VideoHeld = "data-watch-hold";

    private static readonly DateTimeOffset Before = Rally.Ends.AddMinutes(-1);

    private sealed class ClockAt(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private Task<string> PageAsync(string path, DateTimeOffset now) => factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(new ClockAt(now))))
        .CreateClient().GetStringAsync(path);

    [Fact]
    public async Task Until_it_ends_the_rally_leads_and_the_video_waits()
    {
        var page = await PageAsync("/", Before);

        page.Should().ContainAll(Banner, PhoneBar, Tab, VideoHeld, Rally.Name);
        page.IndexOf(Banner, StringComparison.Ordinal).Should().BeLessThan(page.IndexOf("class=\"front\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Once_it_ends_the_front_page_is_as_it_was()
    {
        var page = await PageAsync("/", Rally.Ends);

        page.Should().NotContainAny(Banner, PhoneBar, Tab, VideoHeld);
        page.Should().Contain("data-watch-play");
    }

    [Fact]
    public async Task The_tables_screen_does_not_carry_the_banner() =>
        (await PageAsync("/kiosk/site", Before)).Should().NotContainAny(Banner, PhoneBar);

    [Fact]
    public async Task The_way_to_the_form_keeps_the_flyers_code() =>
        (await PageAsync("/?src=flyer-jobs", Before)).Should().Contain($"href=\"/?src=flyer-jobs#{Rally.Anchor}\"");

    [Theory]
    [InlineData("2026-12-23T12:00:00-05:00", "38 days to go")]
    [InlineData("2027-01-28T23:59:00-05:00", "2 days to go")]
    [InlineData("2027-01-29T00:01:00-05:00", "Tomorrow")]
    [InlineData("2027-01-30T09:00:00-05:00", "Today")]
    public void The_countdown_counts_Philadelphias_days(string now, string expected) =>
        Rally.Countdown(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)).Should().Be(expected);
}
