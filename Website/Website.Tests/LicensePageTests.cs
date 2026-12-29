using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Website.Tests;

/// <summary>The license page credits what the site is made with, and the list is kept by hand.</summary>
public partial class LicensePageTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string SpecimenUrl = "https://fonts.google.com/specimen/";

    [Fact]
    public async Task Every_typeface_the_site_loads_is_credited()
    {
        var page = WebUtility.HtmlDecode(await factory.CreateClient().GetStringAsync("/license"));

        var loaded = LoadedFamily().Matches(page).Select(m => m.Groups["name"].Value).Distinct().ToList();
        var uncredited = loaded.Where(name => !page.Contains($"href=\"{SpecimenUrl}{name}\"", StringComparison.Ordinal));

        loaded.Should().NotBeEmpty("the page's own head names the typefaces the site loads");
        uncredited.Should().BeEmpty("a typeface the site loads belongs in the license page's credits");
    }

    /// <summary>A family in a Google Fonts address, spelled as its specimen page spells it.</summary>
    [GeneratedRegex("[?&]family=(?<name>[^:&\"]+)")]
    private static partial Regex LoadedFamily();
}
