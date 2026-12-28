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
/// The Press dialog (Press.cs, PressRoom.razor): in the front page's menu and
/// at <c>/press</c>, with files that are all there, words that say the same as
/// the press kit, and nothing about the rally once it is over.
/// </summary>
public partial class PressTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private const string MenuItem = "<label class=\"navlink\" for=\"press-open\">Press</label>";
    private const string KitSource = "Brand/Press/press-kit.md";
    private const string AdvisorySource = "Brand/Press/media-advisory.md";
    private const string CompressedCopy = ".gz";
    private const string Navy = "fill=\"#043464\"";
    private const string White = "fill=\"#FFFFFF\"";

    private static readonly DateTimeOffset Before = Rally.Ends.AddMinutes(-1);

    private static IEnumerable<string> Files =>
        Press.Papers.SelectMany(group => group.Items).Select(item => item.Name)
            .Concat(Press.Pictures.SelectMany(picture => picture.Files).Select(file => file.Name));

    public static TheoryData<string> Served => [.. Files];

    private sealed class ClockAt(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private Task<string> PageAsync(string path, DateTimeOffset now) => factory
        .WithWebHostBuilder(builder => builder.ConfigureTestServices(
            services => services.AddSingleton<TimeProvider>(new ClockAt(now))))
        .CreateClient().GetStringAsync(path);

    /// <summary>The dialog alone: the rest of the front page has a rally of its own.</summary>
    private async Task<string> DialogAsync(DateTimeOffset now) =>
        Dialog().Match(await PageAsync(Press.Path, now)).Value;

    [Fact]
    public async Task Its_address_opens_the_dialog_over_the_front_page_under_a_title_of_its_own()
    {
        var page = await PageAsync(Press.Path, Before);

        Radio().Matches(page).Where(m => m.Value.Contains("checked")).Select(m => m.Groups[1].Value)
            .Should().Equal("press-open");
        page.Should().Contain("<title>Press ").And.Contain("rel=\"canonical\"");
    }

    [Fact]
    public async Task It_is_in_the_front_pages_menu_but_not_on_the_tables_screen()
    {
        (await PageAsync("/", Before)).Should().Contain(MenuItem);

        (await PageAsync("/kiosk/site", Before)).Should().NotContain("press-open").And.NotContain(Press.Folder);
    }

    [Theory]
    [MemberData(nameof(Served))]
    public async Task Every_file_it_offers_is_served_and_linked(string name)
    {
        var response = await factory.CreateClient().GetAsync($"/{Press.Folder}{name}", HttpCompletionOption.ResponseHeadersRead);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DialogAsync(Before)).Should().Contain($"href=\"{Press.Folder}{name}\" download=\"{name}\"");
    }

    [Fact]
    public void Every_file_in_the_folder_is_offered()
    {
        var folder = factory.Services.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider.GetDirectoryContents(Press.Folder);

        // The build puts a compressed copy beside each SVG.
        Files.Should().BeEquivalentTo(folder.Select(file => file.Name).Where(name => !name.EndsWith(CompressedCopy, StringComparison.Ordinal)));
        Press.Pictures.Select(picture => picture.Shown).Should().BeSubsetOf(Files);
    }

    [Fact]
    public async Task The_rally_comes_down_from_it_when_it_ends_and_the_rest_stays()
    {
        (await DialogAsync(Before)).Should().Contain(Rally.Name).And.Contain("media-advisory.pdf");

        (await DialogAsync(Rally.Ends)).Should().NotContain(Rally.Name).And.NotContain("media-advisory.pdf")
            .And.NotContain("regulate-ai-now").And.ContainAll("press-kit.pdf", "phillypause-logo.png");
    }

    [Fact]
    public async Task What_to_copy_about_us_is_the_same_in_the_dialog_and_in_the_kit()
    {
        var kit = await File.ReadAllTextAsync(Path.Combine(TestPaths.RepoRoot, KitSource));

        kit.Should().Contain(Press.Boilerplate);
        (await DialogAsync(Before)).Should().Contain(Press.Boilerplate);
    }

    [Theory]
    [InlineData(KitSource)]
    [InlineData(AdvisorySource)]
    public async Task Reporters_get_the_same_address_and_number_from_the_dialog_and_the_papers(string source)
    {
        string[] contact = [$"mailto:{Press.Email}?subject=", Press.Phone, Press.PhoneLink];

        (await File.ReadAllTextAsync(Path.Combine(TestPaths.RepoRoot, source))).Should().ContainAll(contact);
        WebUtility.HtmlDecode(await DialogAsync(Before)).Should().ContainAll(contact);
    }

    [Fact]
    public async Task Every_outside_link_opens_a_new_window_and_every_mail_has_a_subject()
    {
        var links = Link().Matches(await DialogAsync(Before)).Select(link => link.Value).ToList();

        links.Where(link => link.Contains("href=\"https://")).Should().NotBeEmpty()
            .And.OnlyContain(link => link.Contains("target=\"_blank\"") && link.Contains("rel=\"noopener\""));
        links.Where(link => link.Contains("mailto:")).Should().NotBeEmpty().And.OnlyContain(link => link.Contains("?subject="));
    }

    /// <summary>build.cs crops and colors the master; run it again when the master changes.</summary>
    [Theory]
    [InlineData("phillypause-logo.svg", Navy)]
    [InlineData("phillypause-logo-white.svg", White)]
    public void The_logos_are_the_masters_artwork(string name, string ink)
    {
        var offered = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "Website", "Website.Portal", "wwwroot", "press", name));
        var master = File.ReadAllText(Path.Combine(TestPaths.RepoRoot, "Brand", "Logo", "PhillyPause.svg"));

        offered.Should().Contain(ink);
        Shape().Matches(offered).Select(shape => shape.Value).Should().NotBeEmpty()
            .And.Equal(Shape().Matches(master).Select(shape => shape.Value));
    }

    [GeneratedRegex("<input type=\"radio\" name=\"dlg\" id=\"([a-z-]+)\"[^>]*>")]
    private static partial Regex Radio();

    [GeneratedRegex("<div class=\"paneldlg d-press\">.*?(?=<div class=\"paneldlg d-[a-z])", RegexOptions.Singleline)]
    private static partial Regex Dialog();

    [GeneratedRegex("<a [^>]*>")]
    private static partial Regex Link();

    [GeneratedRegex(" d=\"[^\"]+\"")]
    private static partial Regex Shape();
}
