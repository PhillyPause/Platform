using System.Net;
using Dapper;
using ManyHands.Core;
using ManyHands.Data;
using ManyHands.Data.Discord;
using Microsoft.Extensions.DependencyInjection;

namespace ManyHands.Tests;

/// <summary>
/// The public pages, through the real host: what a person sees, what the forms
/// do, and the two things a mail scanner must not be able to do on its own —
/// spend a sign-in link, or unsubscribe someone.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class VolunteerPagesTests(DatabaseFixture db) : IAsyncLifetime
{
    private PortalFactory _portal = null!;

    public Task InitializeAsync()
    {
        _portal = new PortalFactory(db.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _portal.DisposeAsync();

    private async Task<string> SignInLinkAsync(Guid volunteerId) =>
        ManyHandsPaths.RedeemSignIn(await new AuthTokenRepository(db.DataSource).IssueAsync(volunteerId));

    [Fact]
    public async Task A_published_activity_is_on_the_list_and_a_draft_is_not()
    {
        var title = $"Listed {Guid.NewGuid():N}";
        var draftTitle = $"Draft {Guid.NewGuid():N}";
        await TestData.ActivityAsync(db.DataSource, title);
        await TestData.ActivityAsync(db.DataSource, draftTitle, published: false);

        var page = await _portal.Browser().GetStringAsync(ManyHandsPaths.Events);

        Assert.Contains(title, page);
        Assert.DoesNotContain(draftTitle, page);
    }

    [Fact]
    public async Task An_unknown_activity_is_a_404()
    {
        var response = await _portal.Browser().GetAsync(ManyHandsPaths.Activity("no-such-event"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Signing_up_through_the_form_records_the_signup()
    {
        var activity = await TestData.ActivityAsync(db.DataSource);
        var email = TestData.NewEmail();

        var response = await Forms.SubmitAsync(_portal.Browser(), await TestData.PathAsync(db.DataSource, activity), "signup",
            ("Input.DisplayName", "Form Filler"), ("Input.Email", email),
            ("interest", TestData.Tabling.ToString()));

        var page = await response.Content.ReadAsStringAsync();
        Assert.Contains("You are signed up", page);
        Assert.Contains("href=\"mailto:?subject=Come%20with%20me", page);
        Assert.Contains("?src=friend</textarea>", page);

        var volunteers = new VolunteerRepository(db.DataSource);
        var volunteer = await volunteers.GetByEmailAsync(email);
        Assert.NotNull(volunteer);
        var interests = await volunteers.GetInterestIdsAsync(volunteer.Id);
        Assert.Equal([TestData.Tabling], interests.ToArray());
    }

    [Fact]
    public async Task Opening_a_sign_in_link_does_not_spend_it_and_the_button_does()
    {
        var volunteerId = await new VolunteerRepository(db.DataSource).UpsertByEmailAsync(TestData.NewEmail(), "Scanned");
        var link = await SignInLinkAsync(volunteerId);
        var scanner = _portal.Browser();

        // What a mail scanner does: open the link, and nothing else.
        await scanner.GetAsync(link);
        await scanner.GetAsync(link);

        var person = _portal.Browser();
        var signedIn = await Forms.SubmitAsync(person, link, "redeem");

        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal("/", signedIn.Headers.Location?.PathAndQuery);
        Assert.Contains("Hello, Scanned", await person.GetStringAsync(ManyHandsPaths.Me));
    }

    [Fact]
    public async Task A_spent_link_sends_the_person_back_to_ask_again()
    {
        var volunteerId = await new VolunteerRepository(db.DataSource).UpsertByEmailAsync(TestData.NewEmail(), "Twice");
        var link = await SignInLinkAsync(volunteerId);
        await Forms.SubmitAsync(_portal.Browser(), link, "redeem");

        var again = await Forms.SubmitAsync(_portal.Browser(), link, "redeem");

        Assert.Equal($"{ManyHandsPaths.SignIn}?expired=true", again.Headers.Location?.PathAndQuery);
    }

    [Fact]
    public async Task My_page_needs_a_sign_in()
    {
        var response = await _portal.Browser().GetAsync(ManyHandsPaths.Me);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.StartsWith(ManyHandsPaths.SignIn, response.Headers.Location?.AbsolutePath);
    }

    [Fact]
    public async Task Asking_for_a_sign_in_link_says_the_same_thing_for_any_address()
    {
        var response = await Forms.SubmitAsync(_portal.Browser(), ManyHandsPaths.SignIn, "sign-in",
            ("Input.Email", TestData.NewEmail()));

        Assert.Contains("Check your email", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Signing_in_is_the_front_page_with_its_dialog_open()
    {
        var page = await _portal.Browser().GetStringAsync(ManyHandsPaths.SignIn);

        Assert.Contains("id=\"signin-open\" class=\"dlgtoggle\" checked", page);
        Assert.Contains("Welcome back", page);
    }

    [Fact]
    public async Task The_code_from_the_email_signs_in_and_goes_back_where_it_was_asked()
    {
        var email = TestData.NewEmail();
        var volunteerId = await new VolunteerRepository(db.DataSource).UpsertByEmailAsync(email, "Coded");
        var code = await new AuthTokenRepository(db.DataSource).IssueCodeAsync(volunteerId);
        var person = _portal.Browser();

        var signedIn = await Forms.SubmitAsync(person, $"{ManyHandsPaths.SignIn}?ReturnUrl=%2Fvolunteer%2Fme", "sign-in-code",
            ("Code.Email", email), ("Code.Digits", SignInCode.Show(code)));

        Assert.Equal(HttpStatusCode.Redirect, signedIn.StatusCode);
        Assert.Equal(ManyHandsPaths.Me, signedIn.Headers.Location?.PathAndQuery);
        Assert.Contains("Hello, Coded", await person.GetStringAsync(ManyHandsPaths.Me));
    }

    [Fact]
    public async Task A_wrong_code_says_so_and_signs_nobody_in()
    {
        var email = TestData.NewEmail();
        var volunteerId = await new VolunteerRepository(db.DataSource).UpsertByEmailAsync(email, "Wrong");
        var code = await new AuthTokenRepository(db.DataSource).IssueCodeAsync(volunteerId);
        var wrong = code == "000000" ? "000001" : "000000";
        var person = _portal.Browser();

        var response = await Forms.SubmitAsync(person, ManyHandsPaths.SignIn, "sign-in-code",
            ("Code.Email", email), ("Code.Digits", wrong));

        Assert.Contains("That code is not right", await response.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Redirect, (await person.GetAsync(ManyHandsPaths.Me)).StatusCode);
    }

    [Fact]
    public async Task Opening_an_unsubscribe_link_asks_and_the_button_unsubscribes()
    {
        var volunteers = new VolunteerRepository(db.DataSource);
        var volunteer = (await volunteers.GetByIdAsync(
            await volunteers.UpsertByEmailAsync(TestData.NewEmail(), "Leaver")))!;
        var link = ManyHandsPaths.Unsubscribe(volunteer.CommsKey);

        await _portal.Browser().GetAsync(link);
        Assert.True((await volunteers.GetByIdAsync(volunteer.Id))!.CanReceiveEmail);

        await Forms.SubmitAsync(_portal.Browser(), link, "unsubscribe");
        Assert.False((await volunteers.GetByIdAsync(volunteer.Id))!.CanReceiveEmail);
    }

    [Fact]
    public async Task Opening_a_confirmation_link_does_nothing_and_the_button_confirms_and_signs_in()
    {
        var volunteers = new VolunteerRepository(db.DataSource);
        var joined = Assert.IsType<JoinResult.Ok>(await volunteers.JoinAsync("confirmer", TestData.NewEmail(), []));
        var link = ManyHandsPaths.ConfirmJoin(await new AuthTokenRepository(db.DataSource).IssueConfirmationAsync(joined.VolunteerId));

        var opened = await _portal.Browser().GetStringAsync(link);
        Assert.Null((await volunteers.GetByIdAsync(joined.VolunteerId))!.EmailVerifiedAt);
        var key = (await volunteers.GetByIdAsync(joined.VolunteerId))!.CommsKey;

        // The front page, with the question in a dialog: the button, and the
        // way out as a link beside it.
        Assert.Contains("id=\"confirm-open\" class=\"dlgtoggle\" checked", opened);
        Assert.Contains("Is this you, Confirmer?", opened);
        Assert.Contains($"href=\"{ManyHandsPaths.Remove(key)}\"", opened);

        var person = _portal.Browser();
        var answer = await Forms.SubmitAsync(person, link, "confirm");

        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.Equal(ManyHandsPaths.Welcome, answer.Headers.Location?.PathAndQuery);
        Assert.NotNull((await volunteers.GetByIdAsync(joined.VolunteerId))!.EmailVerifiedAt);

        var welcome = await person.GetStringAsync(ManyHandsPaths.Welcome);
        Assert.Contains("id=\"welcome-open\" class=\"dlgtoggle\" checked", welcome);
        Assert.Contains("You are in, Confirmer", welcome);
        Assert.Contains("href=\"mailto:?subject=Join%20PhillyPause%20with%20me", welcome);
        Assert.Contains("Signed in as <strong>Confirmer</strong>", welcome);
        Assert.Contains("<label class=\"signupbtn\" for=\"dlg-none\">Back to the front page</label>", welcome);

        Assert.Contains("This link has done its job", await _portal.Browser().GetStringAsync(link));
    }

    [Fact]
    public async Task Opening_a_removal_link_asks_and_the_button_removes()
    {
        var volunteers = new VolunteerRepository(db.DataSource);
        var joined = Assert.IsType<JoinResult.Ok>(await volunteers.JoinAsync("Mistaken", TestData.NewEmail(), []));
        var link = ManyHandsPaths.Remove((await volunteers.GetByIdAsync(joined.VolunteerId))!.CommsKey);

        var opened = await _portal.Browser().GetStringAsync(link);
        Assert.False((await volunteers.GetByIdAsync(joined.VolunteerId))!.IsDeleted);
        Assert.Contains("id=\"remove-open\" class=\"dlgtoggle\" checked", opened);

        var person = _portal.Browser();
        await Forms.SignInAsync(person, db.DataSource, joined.VolunteerId);
        var answer = await Forms.SubmitAsync(person, link, "remove");

        Assert.Equal($"{link}?removed=true", answer.Headers.Location?.PathAndQuery);
        var done = await person.GetStringAsync(answer.Headers.Location!.PathAndQuery);
        Assert.Contains("you are off our list", done);
        Assert.DoesNotContain("Signed in as", done);
        Assert.True((await volunteers.GetByIdAsync(joined.VolunteerId))!.IsDeleted);
    }

    [Fact]
    public async Task A_mail_clients_one_click_unsubscribe_needs_no_token()
    {
        var volunteers = new VolunteerRepository(db.DataSource);
        var volunteer = (await volunteers.GetByIdAsync(
            await volunteers.UpsertByEmailAsync(TestData.NewEmail(), "One Click")))!;

        var response = await _portal.Browser().PostAsync(
            ManyHandsPaths.OneClickUnsubscribe(volunteer.CommsKey),
            new FormUrlEncodedContent([new("List-Unsubscribe", "One-Click")]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await volunteers.GetByIdAsync(volunteer.Id))!.CanReceiveEmail);
    }

    [Fact]
    public async Task The_public_calendar_carries_dated_work_and_an_unknown_personal_feed_is_a_404()
    {
        var title = $"Calendar {Guid.NewGuid():N}";
        await TestData.ActivityAsync(db.DataSource, title);
        var browser = _portal.Browser();

        var feed = await browser.GetStringAsync(ManyHandsPaths.Calendar);
        var missing = await browser.GetAsync(ManyHandsPaths.PersonalCalendar(Guid.NewGuid()));

        Assert.Contains($"SUMMARY:{title}", feed);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task One_activity_can_be_added_to_a_calendar_and_an_unknown_one_is_a_404()
    {
        var title = $"Calendar {Guid.NewGuid():N}";
        var path = await TestData.PathAsync(db.DataSource, await TestData.ActivityAsync(db.DataSource, title));
        var browser = _portal.Browser();

        var file = await browser.GetAsync($"{path}/calendar.ics");
        var missing = await browser.GetAsync(ManyHandsPaths.ActivityCalendar("no-such-activity"));

        Assert.Equal("text/calendar", file.Content.Headers.ContentType?.MediaType);
        var ics = await file.Content.ReadAsStringAsync();
        Assert.Contains($"SUMMARY:{title}", ics);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(ics, "BEGIN:VEVENT"));
        Assert.DoesNotContain("X-WR-CALNAME", ics);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Deleting_yourself_anonymises_the_record_and_signs_you_out()
    {
        var email = TestData.NewEmail();
        var volunteerId = await new VolunteerRepository(db.DataSource).UpsertByEmailAsync(email, "Goodbye");
        var browser = _portal.Browser();
        await Forms.SubmitAsync(browser, await SignInLinkAsync(volunteerId), "redeem");

        await Forms.SubmitAsync(browser, ManyHandsPaths.Me, "delete", ("Delete.Confirm", "true"));

        await using var conn = await db.DataSource.OpenConnectionAsync();
        var row = await conn.QuerySingleAsync<(string Name, string? Email, bool Deleted)>(
            "SELECT display_name, email, is_deleted FROM volunteers WHERE id = @volunteerId", new { volunteerId });
        Assert.True(row.Deleted);
        Assert.Null(row.Email);
        Assert.Equal(HttpStatusCode.Redirect, (await browser.GetAsync(ManyHandsPaths.Me)).StatusCode);
    }

    [Fact]
    public async Task My_page_is_in_sections_with_a_summary_at_the_top()
    {
        var volunteer = await TestData.VolunteerAsync(db.DataSource, "Sectioned Person");
        var browser = _portal.Browser();
        await Forms.SignInAsync(browser, db.DataSource, volunteer.Id);

        var page = await browser.GetStringAsync(ManyHandsPaths.Me);

        Assert.Contains("Hello, Sectioned Person", page);
        Assert.Contains("aria-labelledby=\"short-head\"", page);
        foreach (var (id, heading) in new[]
                 {
                     ("signups", "My signups"), ("interests", "What I like doing"), ("email", "Email and notifications"),
                     ("discord", "Discord"), ("calendar", "Calendar feed"), ("data", "My data")
                 })
        {
            Assert.Matches($"<section id=\"{id}\"[^>]*>\\s*(<div class=\"mh-panel-head\">\\s*)?<h2 id=\"{id}-head\">{heading}</h2>", page);
            Assert.Contains($"href=\"{ManyHandsPaths.Me}#{id}\"", page);
        }
        Assert.Contains(ManyHandsPaths.PersonalCalendar(volunteer.CalendarKey), page);
        Assert.Contains($"href=\"{ManyHandsPaths.Export}\"", page);
    }

    /// <summary>Another form on the page posting must not redraw the email box unticked, for the next Save to unsubscribe.</summary>
    [Fact]
    public async Task Cancelling_a_signup_leaves_the_email_box_as_saved()
    {
        var activity = await TestData.ActivityAsync(db.DataSource);
        var volunteer = await TestData.VolunteerAsync(db.DataSource, "Box Keeper");
        await new SignupRepository(db.DataSource).SignUpAsync(activity, "Box Keeper", volunteer.Email!, []);
        var signup = Assert.Single(await new SignupRepository(db.DataSource).GetForVolunteerAsync(volunteer.Id));
        Assert.True(volunteer.CanReceiveEmail);
        var browser = _portal.Browser();
        await Forms.SignInAsync(browser, db.DataSource, volunteer.Id);

        var response = await Forms.SubmitAsync(browser, ManyHandsPaths.Me, "cancel", ("Cancel.SignupId", signup.SignupId.ToString()));
        var page = await response.Content.ReadAsStringAsync();

        Assert.Contains("your place has gone to the next person", page);
        Assert.Matches("<input[^>]*(name=\"Interests.EmailOptIn\"[^>]*checked|checked[^>]*name=\"Interests.EmailOptIn\")", page);
    }

    [Fact]
    public async Task A_Discord_link_asks_a_stranger_to_sign_in_and_links_on_the_button_only()
    {
        var links = _portal.Services.GetRequiredService<DiscordLinks>();
        var discordId = (ulong)Random.Shared.NextInt64(1L << 50, 1L << 60);
        var path = ManyHandsPaths.LinkDiscord(links.Issue(discordId, "maya"));
        var volunteer = await TestData.VolunteerAsync(db.DataSource, "Maya Discord");
        var queries = new DiscordQueries(db.DataSource);

        var stranger = await _portal.Browser().GetStringAsync(path);
        Assert.Contains(ManyHandsPaths.SignIn, stranger);

        var browser = _portal.Browser();
        await Forms.SignInAsync(browser, db.DataSource, volunteer.Id);
        Assert.Contains("Link my Discord", await browser.GetStringAsync(path));
        Assert.Null(await queries.GetVolunteerByDiscordIdAsync(discordId));

        await Forms.SubmitAsync(browser, path, "link-discord");
        Assert.Equal(volunteer.Id, (await queries.GetVolunteerByDiscordIdAsync(discordId))!.Id);

        await Forms.SubmitAsync(browser, ManyHandsPaths.Me, "unlink-discord");
        Assert.Null(await queries.GetVolunteerByDiscordIdAsync(discordId));
    }

    [Fact]
    public async Task A_forged_Discord_link_is_not_found()
    {
        var response = await _portal.Browser().GetAsync(ManyHandsPaths.LinkDiscord("forged"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
