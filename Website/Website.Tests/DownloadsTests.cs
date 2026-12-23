using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Website.Portal;

namespace Website.Tests;

/// <summary>
/// The Downloads dialog (Downloads.cs): <c>/downloads</c> is the front page
/// with it open, everything it lists is there to download, and the rally's
/// flyers come down with the rally.
/// </summary>
public partial class DownloadsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Opener = "for=\"downloads-open\"";
    private const string PdfType = "application/pdf";
    private const string PictureType = "image/webp";

    private static readonly DateTimeOffset Before = Rally.Ends.AddMinutes(-1);

    public static TheoryData<string, string> Served
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var item in Downloads.All.SelectMany(group => group.Items))
            {
                data.Add(item.PictureHref, PictureType);
                foreach (var file in item.Files)
                    data.Add(file.Href, PdfType);
            }
            return data;
        }
    }

    private sealed class ClockAt(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private Task<string> PageAsync(string path, DateTimeOffset now) => factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(new ClockAt(now))))
        .CreateClient().GetStringAsync(path);

    [Fact]
    public async Task Its_address_opens_the_dialog_over_the_front_page()
    {
        var page = await PageAsync(Downloads.Path, Before);

        Radio().Matches(page).Where(m => m.Value.Contains("checked")).Select(m => m.Groups[1].Value)
            .Should().Equal("downloads-open");
        page.Should().Contain("rel=\"canonical\"");
    }

    [Fact]
    public async Task Every_file_has_a_button_that_downloads_it()
    {
        var page = await PageAsync("/", Before);

        foreach (var file in Downloads.All.SelectMany(group => group.Items).SelectMany(item => item.Files))
            page.Should().Contain($"href=\"{file.Href}\" download=\"{file.Name}\"");
        page.Should().Contain(Opener).And.NotContain("-0.0 MB");
    }

    [Theory]
    [MemberData(nameof(Served))]
    public async Task Everything_it_lists_is_served(string href, string type)
    {
        var response = await factory.CreateClient().GetAsync("/" + href, HttpCompletionOption.ResponseHeadersRead);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be(type);
    }

    [Fact]
    public async Task The_flyers_come_down_with_the_rally()
    {
        var page = await PageAsync("/", Rally.Ends);

        page.Should().NotContainAny(Opener, "regulate-ai-now-");
    }

    [Fact]
    public async Task The_tables_screen_offers_nothing_to_download() =>
        (await PageAsync("/kiosk/site", Before)).Should().NotContain(Opener);

    [GeneratedRegex("<input type=\"radio\" name=\"dlg\" id=\"([a-z-]+)\"[^>]*>")]
    private static partial Regex Radio();
}
