using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Website.Portal;

namespace Website.Tests;

/// <summary>
/// What a security scan of phillypause.org looks for from the app itself:
/// HSTS on every HTTPS answer in production, and a security.txt that says
/// where to report a problem. The HTTP-to-HTTPS redirect, the minimum TLS
/// version and DMARC are Cloudflare's (HOSTING.md).
/// </summary>
public class SecurityHeaderTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string LiveHost = "https://phillypause.org";
    private const string OneYear = "max-age=31536000";

    private HttpClient ProductionBehindTheProxy()
    {
        var client = factory
            .WithWebHostBuilder(builder => builder.UseEnvironment("Production"))
            .CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri(LiveHost),
                AllowAutoRedirect = false,
            });
        client.DefaultRequestHeaders.Add("X-Forwarded-Proto", "https");
        return client;
    }

    [Fact]
    public async Task Production_sends_HSTS_for_a_year_when_the_proxy_says_HTTPS()
    {
        var response = await ProductionBehindTheProxy().GetAsync("/");

        response.Headers.GetValues("Strict-Transport-Security").Should().Equal(OneYear);
    }

    [Fact]
    public async Task Security_txt_names_a_contact_and_expires_within_a_year()
    {
        var response = await factory.CreateClient().GetAsync(SecurityTxt.Path);
        var text = await response.Content.ReadAsStringAsync();

        response.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");
        text.Should().Contain($"Contact: {SecurityTxt.Contact}")
            .And.Contain($"Canonical: {LiveHost}{SecurityTxt.Path}");
        var expires = DateTimeOffset.Parse(text.Split('\n')
            .Single(line => line.StartsWith("Expires: ", StringComparison.Ordinal))["Expires: ".Length..]);
        expires.Should().BeAfter(DateTimeOffset.UtcNow.AddDays(300))
            .And.BeBefore(DateTimeOffset.UtcNow.AddDays(366));
    }
}
