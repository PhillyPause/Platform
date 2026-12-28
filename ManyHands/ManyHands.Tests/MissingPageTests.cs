using System.Net;
using System.Text.RegularExpressions;
using ManyHands.Core;

namespace ManyHands.Tests;

/// <summary>
/// An address that leads nowhere is a 404 that shows the front page with its
/// Not found dialog, whoever asks. Signed in is the hard case: the page's
/// layout then carries the Sign out form, and swapping that layout for another
/// while the form is being registered fails the whole request (Routes.razor).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed partial class MissingPageTests(DatabaseFixture db) : IAsyncLifetime
{
    private const string SignedInAs = "Lost Reader";
    private const string Missing = "/nope";
    private const string SignOutForm = "account-sign-out";
    private const string NotFoundDialog = "aria-labelledby=\"notfounddlg-title\"";

    private PortalFactory _portal = null!;

    public Task InitializeAsync()
    {
        _portal = new PortalFactory(db.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _portal.DisposeAsync();

    private async Task<HttpClient> SignedInAsync(VolunteerRole role = VolunteerRole.Member)
    {
        var volunteer = await TestData.VolunteerAsync(db.DataSource, SignedInAs, role);
        var browser = _portal.Browser();
        await Forms.SignInAsync(browser, db.DataSource, volunteer.Id);
        return browser;
    }

    public static TheoryData<string> MissingAddresses =>
    [
        Missing,
        "/nope/deeper",
        "/nope.json",
        "/team/nope",
        "/events/nope",
        "/act/call/nobody-at-all",
        "/act/write/nobody-at-all",
        "/act/write?to=nobody-at-all",
        "/act/officials/nobody-at-all",
        "/act/learn/nothing-at-all",
    ];

    [Theory]
    [MemberData(nameof(MissingAddresses))]
    public async Task Signed_in_a_missing_address_is_a_404_with_the_not_found_page(string address)
    {
        var browser = await SignedInAsync(VolunteerRole.Organizer);

        var response = await browser.GetAsync(address);

        var page = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(NotFoundDialog, page);
        Assert.Contains(SignedInAs, page);
    }

    [Theory]
    [MemberData(nameof(MissingAddresses))]
    public async Task Signed_out_a_missing_address_is_a_404_with_the_not_found_page(string address)
    {
        var response = await _portal.Browser().GetAsync(address);

        var page = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(NotFoundDialog, page);
        Assert.DoesNotContain(SignedInAs, page);
    }

    [Fact]
    public async Task Signing_out_works_from_the_not_found_page()
    {
        var browser = await SignedInAsync();
        var missing = await (await browser.GetAsync(Missing)).Content.ReadAsStringAsync();
        var form = SignOut().Match(missing);

        Assert.True(form.Success);

        // A form with no action posts to the address it was shown at.
        await browser.PostAsync(form.Groups["action"] is { Success: true } action ? action.Value : Missing, new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                ["_handler"] = SignOutForm,
                ["__RequestVerificationToken"] = form.Groups["token"].Value
            }));

        Assert.DoesNotContain(SignedInAs, await browser.GetStringAsync("/"));
    }

    [GeneratedRegex("<form(?=[^>]*class=\"account-signout\")(?:[^>]*action=\"(?<action>[^\"]*)\")?.*?name=\"__RequestVerificationToken\" value=\"(?<token>[^\"]+)\"",
        RegexOptions.Singleline)]
    private static partial Regex SignOut();
}
