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
    private const string SignIdeas = "sign-ideas.pdf";
    private const int OneLineOnAPhone = 33;

    private static readonly DateTimeOffset Before = Rally.Ends.AddMinutes(-1);

    private static IEnumerable<Downloads.Item> Items => Downloads.All.SelectMany(group => group.Items);

    public static TheoryData<string> Served => [.. Items.Select(item => item.Href)];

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
    public async Task Every_file_has_a_row_that_downloads_it_and_an_eye_that_opens_it_in_a_new_tab()
    {
        var page = await PageAsync("/", Before);

        var links = Link().Matches(page).Select(link => link.Value).ToList();
        foreach (var item in Items)
        {
            var toFile = links.Where(link => link.Contains($"href=\"{item.Href}\"") && link.Contains("class=\"dl")).ToList();
            toFile.Should().HaveCount(2);
            toFile[0].Should().Contain($"download=\"{item.Name}\"").And.Contain(item.Title).And.NotContain("target=");
            toFile[1].Should().ContainAll("target=\"_blank\"", "rel=\"noopener\"", $"aria-label=\"Open {item.Title}\"")
                .And.NotContain("download=");
        }
        page.Should().Contain(Opener);
    }

    [Fact]
    public void Every_title_fits_one_line_on_a_phone() =>
        Items.Should().OnlyContain(item => item.Title.Length <= OneLineOnAPhone);

    [Fact]
    public async Task The_one_not_to_miss_comes_first_with_its_flag_after_its_title()
    {
        var flagged = Items.Where(item => item.Flag is not null).Should().ContainSingle().Which;

        var page = await PageAsync("/", Before);

        Items.First().Should().Be(flagged);
        Link().Matches(page).Select(link => link.Value).First(link => link.Contains(flagged.Href) && link.Contains("dlmust"))
            .Should().MatchRegex(Regex.Escape(flagged.Title) + @"\s+<span class=""dlflag"">" + Regex.Escape($"({flagged.Flag})</span>"));
    }

    [Fact]
    public async Task A_groups_note_is_at_the_foot_of_the_dialog_after_every_group()
    {
        var note = Downloads.All.Select(group => group.Note).OfType<string>().Should().ContainSingle().Which;

        var page = await PageAsync("/", Before);

        page.IndexOf(note, StringComparison.Ordinal).Should().BeGreaterThan(page.IndexOf(Items.Last().Href, StringComparison.Ordinal));
        (await PageAsync("/", Rally.Ends)).Should().NotContain(note);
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

        Items.Select(item => item.Name).Should().BeEquivalentTo(folder.Select(file => file.Name));
    }

    [Fact]
    public async Task The_rallys_papers_come_down_with_the_rally_and_the_rest_stay()
    {
        var page = await PageAsync("/", Rally.Ends);

        page.Should().NotContain($"\"{FlyerName}").And.ContainAll(Opener, SignIdeas);
    }

    [Fact]
    public async Task The_tables_screen_offers_nothing_to_download() =>
        (await PageAsync("/kiosk/site", Before)).Should().NotContain(Opener);

    [GeneratedRegex("<input type=\"radio\" name=\"dlg\" id=\"([a-z-]+)\"[^>]*>")]
    private static partial Regex Radio();

    [GeneratedRegex("<a [^>]*>.*?</a>", RegexOptions.Singleline)]
    private static partial Regex Link();
}
