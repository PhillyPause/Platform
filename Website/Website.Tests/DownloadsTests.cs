using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Website.Portal;

namespace Website.Tests;

/// <summary>
/// The Downloads dialog (Downloads.cs): <c>/downloads</c> is the front page
/// with it open, everything it lists is there to download and everything there
/// is listed, and the rally's own papers come down with the rally.
/// </summary>
public partial class DownloadsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string Opener = "for=\"downloads-open\"";
    private const string PdfType = "application/pdf";
    private const string FlyerName = "regulate-ai-now-";
    private const string SignName = "sign-regulate-ai-now.pdf";

    private static readonly DateTimeOffset Before = Rally.Ends.AddMinutes(-1);

    private static IEnumerable<Downloads.File> Files =>
        Downloads.All.SelectMany(group => group.Items).SelectMany(item => item.Files);

    public static TheoryData<string> Served => [.. Files.Select(file => file.Href)];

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

        foreach (var file in Files)
            page.Should().Contain($"href=\"{file.Href}\" download=\"{file.Name}\"");
        page.Should().Contain(Opener).And.NotContainAny("-0.0 MB", " 0 KB");
    }

    [Theory]
    [MemberData(nameof(Served))]
    public async Task Everything_it_lists_is_served(string href)
    {
        var response = await factory.CreateClient().GetAsync("/" + href, HttpCompletionOption.ResponseHeadersRead);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be(PdfType);
    }

    [Fact]
    public void Every_file_in_the_folder_is_listed_once()
    {
        var folder = factory.Services.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider.GetDirectoryContents(Downloads.Folder);

        Files.Select(file => file.Name).Should().BeEquivalentTo(folder.Select(file => file.Name));
    }

    [Fact]
    public async Task The_rallys_papers_come_down_with_the_rally_and_the_rest_stay()
    {
        var page = await PageAsync("/", Rally.Ends);

        page.Should().NotContain($"\"{FlyerName}").And.ContainAll(Opener, SignName);
    }

    [Fact]
    public async Task The_tables_screen_offers_nothing_to_download() =>
        (await PageAsync("/kiosk/site", Before)).Should().NotContain(Opener);

    [GeneratedRegex("<input type=\"radio\" name=\"dlg\" id=\"([a-z-]+)\"[^>]*>")]
    private static partial Regex Radio();
}
