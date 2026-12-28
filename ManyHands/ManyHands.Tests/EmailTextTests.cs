using System.Net;
using System.Text.RegularExpressions;
using FluentAssertions;
using ManyHands.Core;
using ManyHands.Data;
using ManyHands.Data.Email;

namespace ManyHands.Tests;

/// <summary>
/// The emails volunteers actually read. These pin the load-bearing parts: the
/// time is Philadelphia's and says so, a waitlist is never described as a
/// confirmation, mail that is not a sign-in link always carries a way out, and
/// the text version says and links everything the HTML does.
/// </summary>
public sealed partial class EmailTextTests
{
    private const string Title = "Saturday flyering";
    private const string Slug = "saturday-flyering";
    private const string Where = "Clark Park";
    private const string UnsubscribeUrl = "https://example.test/volunteer/unsubscribe/abc";
    private const string ConfirmUrl = "https://example.test/volunteer/confirm/abc";
    private const string RemoveUrl = "https://example.test/volunteer/remove/def";
    private const string SignInUrl = "https://example.test/volunteer/sign-in/xyz";
    private const string JoinUrl = "https://example.test/volunteer/join/xyz";
    private const string SendToAFriend = "Send to a friend</a>";

    private static readonly EmailSite Site = new("https://example.test");
    private static readonly string ManageUrl = Site.Link(ManyHandsPaths.Me);
    private static readonly TimeSpan Month = TimeSpan.FromDays(30);

    // 14:00 UTC on an August Saturday is 10:00 AM in Philadelphia.
    private static readonly DateTimeOffset AugustSaturday = new(2026, 8, 22, 14, 0, 0, TimeSpan.Zero);

    private static readonly EmailActivity Flyering = new(Title, Slug, AugustSaturday, Where);

    private static readonly EmailActivity Ongoing = new("Call your representative", "call-your-representative", null, null);

    private static readonly EmailActivity Featured = Flyering with
    {
        Feature = new("/img/banner.jpg", "Come on Saturday", "/", "The Guide", "/downloads/guide.pdf")
    };

    private static readonly DateOnly Monday = new(2027, 1, 4);

    private static readonly PartnerWeek Week = new(
        Yours:
        [
            new(Guid.NewGuid(), "Pen & Pencil Club", new NextStep(NextKind.Answer, Monday.AddDays(-2), IsDue: true)),
            new(Guid.NewGuid(), "EA Philadelphia", new NextStep(NextKind.FollowUp, Monday.AddDays(2)))
        ],
        Nobodys: [new(Guid.NewGuid(), "Code for Philly", new NextStep(NextKind.FollowUp, Monday, IsDue: true))],
        Closed: [new(Guid.NewGuid(), Guid.NewGuid(), "IGDA Philly", null, AskRung.Share, "City Hall rally")],
        Event: new("City Hall rally", "city-hall-rally", new DateOnly(2027, 1, 30), new PartnerTotals(64, 12, 3, 1), YoursToAsk: 4, Nobodys: 48));

    /// <summary>Every email there is, by name.</summary>
    private static Dictionary<string, EmailContent> All(string name = "Maya", EmailActivity? activity = null)
    {
        var about = activity ?? Flyering;
        return new()
        {
            ["sign-in"] = EmailTemplates.MagicLink(Site, name, SignInUrl, "042917", TimeSpan.FromMinutes(20)),
            ["signed up"] = EmailTemplates.SignupConfirmation(Site, name, about, waitlisted: false, UnsubscribeUrl),
            ["signed up, unconfirmed"] = EmailTemplates.SignupConfirmation(Site, name, about, waitlisted: false, UnsubscribeUrl, ConfirmUrl),
            ["waitlist"] = EmailTemplates.SignupConfirmation(Site, name, about, waitlisted: true, UnsubscribeUrl),
            ["promoted"] = EmailTemplates.WaitlistPromoted(Site, name, about, UnsubscribeUrl),
            ["reminder"] = EmailTemplates.ActivityReminder(Site, name, about, UnsubscribeUrl),
            ["interest"] = EmailTemplates.InterestPing(Site, name, about, UnsubscribeUrl),
            ["invite"] = EmailTemplates.Invite(Site, name, "Come along.\nIt is fun.", JoinUrl, TimeSpan.FromDays(14)),
            ["join"] = EmailTemplates.ConfirmJoin(Site, name, ConfirmUrl, RemoveUrl, Month),
            ["nudge"] = EmailTemplates.ConfirmNudge(Site, name, ConfirmUrl, RemoveUrl),
            ["partners"] = EmailTemplates.PartnersMonday(Site, name, Week, Monday, UnsubscribeUrl),
            ["welcome"] = EmailTemplates.Welcome(Site, name, UnsubscribeUrl)
        };
    }

    public static TheoryData<string> Names => [.. All().Keys];

    [Fact]
    public void An_august_instant_reads_as_eastern_daylight_time() =>
        LocalTime.Format(AugustSaturday).Should().Be("Saturday, August 22 at 10:00 AM (Eastern time)");

    [Fact]
    public void A_january_instant_crosses_back_to_standard_time() =>
        LocalTime.Format(new DateTimeOffset(2026, 1, 24, 14, 0, 0, TimeSpan.Zero))
            .Should().Contain("9:00 AM (Eastern time)");

    [Fact]
    public void Only_the_instant_matters_not_the_offset_it_was_written_with() =>
        LocalTime.Format(new DateTimeOffset(2026, 8, 22, 10, 0, 0, TimeSpan.FromHours(-4)))
            .Should().Be(LocalTime.Format(AugustSaturday));

    [Fact]
    public void The_sign_in_email_carries_the_link_the_code_and_their_lifetime_and_no_unsubscribe()
    {
        var (subject, body, html) = All()["sign-in"];

        subject.Should().Contain("sign-in").And.Contain("code").And.Contain("PhillyPause");
        body.Should().Contain("Hi Maya,").And.Contain(SignInUrl).And.Contain("042917").And.Contain("20 minutes");
        html.Should().Contain(">042917<", "a code split in two is hard to select and copy");

        // Requested by the recipient: an unsubscribe here would let someone
        // opt out of their own sign-in.
        body.Should().NotContainEquivalentOf("unsubscribe").And.NotContain("Stop receiving");
        html.Should().NotContain("Stop receiving");
    }

    [Fact]
    public void A_confirmation_states_the_local_time_and_the_place()
    {
        var (subject, body, _) = All()["signed up"];

        subject.Should().Be($"Signed up: {Title}");
        body.Should().Contain($"You are signed up for {Title}.")
            .And.Contain("10:00 AM (Eastern time)")
            .And.Contain(Where)
            .And.NotContain("2:00 PM")
            .And.NotContain("waitlist");
    }

    [Fact]
    public void A_waitlisted_volunteer_is_told_the_truth_and_not_asked_to_bring_anyone()
    {
        var (subject, body, html) = All()["waitlist"];

        subject.Should().Be($"On the waitlist: {Title}");
        body.Should().Contain($"You are on the waitlist for {Title}.")
            .And.NotContain("You are signed up for").And.NotContain("Bring a friend");
        html.Should().NotContain(SendToAFriend);
    }

    [Fact]
    public void Ongoing_work_does_not_claim_a_time_or_a_place()
    {
        var (_, body, html) = All(activity: Ongoing)["signed up"];

        body.Should().Contain("Ongoing").And.Contain("To be confirmed").And.NotContain("calendar");
        html.Should().NotContain("calendar.ics");
    }

    [Fact]
    public void A_reminder_includes_the_meeting_link_only_when_there_is_one()
    {
        const string meeting = "https://meet.example.test/abc";

        var with = All(activity: Flyering with { MeetingUrl = meeting })["reminder"];
        var without = All()["reminder"];

        with.Body.Should().Contain(meeting);
        with.Html.Should().Contain($"href=\"{meeting}\"");
        without.Body.Should().NotContain("Join online");
        without.Html.Should().NotContain("Join online");
    }

    [Fact]
    public void A_meeting_link_that_is_not_a_web_address_is_never_a_link() =>
        All(activity: Flyering with { MeetingUrl = "javascript:alert(1)" })["reminder"].Html.Should().NotContain("javascript:");

    [Theory]
    [InlineData("signed up")]
    [InlineData("waitlist")]
    [InlineData("promoted")]
    [InlineData("reminder")]
    [InlineData("interest")]
    [InlineData("welcome")]
    public void Every_message_nobody_asked_for_offers_a_way_out(string name)
    {
        All()[name].Body.Should().Contain(UnsubscribeUrl);
        All()[name].Html.Should().Contain($"href=\"{UnsubscribeUrl}\"");
    }

    /// <summary>
    /// Joining emails go to an address nobody has confirmed, so the way out is
    /// removal, not just silence: someone else may have typed it.
    /// </summary>
    [Fact]
    public void Both_joining_emails_offer_removal_as_plainly_as_the_confirmation()
    {
        JoiningEmails("M").SelectMany(e => new[] { e.Body, e.Html })
            .Should().AllSatisfy(body => body.Should().Contain(ConfirmUrl).And.Contain(RemoveUrl));
        All()["nudge"].Body.Should().Contain("last reminder");
    }

    /// <summary>
    /// The click is the point of a joining email, so the HTML makes it a
    /// button, with the link written out for a client that will not follow it.
    /// </summary>
    [Fact]
    public void Both_joining_emails_make_the_confirm_link_a_button() =>
        JoiningEmails("Maya").Should().AllSatisfy(e => e.Html.Should()
            .Contain($"""<a href="{ConfirmUrl}" target="_blank" style="display:inline-block;""")
            .And.Contain("Confirm my email</a>")
            .And.Contain("Copy this link into your browser")
            .And.Contain("Hi Maya,"));

    [Theory]
    [MemberData(nameof(Names))]
    public void Every_email_shows_the_logo_and_has_a_plain_text_version(string name)
    {
        var (_, body, html) = All()[name];

        html.Should().Contain($"<img src=\"{Site.LogoUrl}\"").And.Contain("alt=\"PhillyPause\"");
        body.Should().NotBeNullOrWhiteSpace().And.NotMatchRegex("<[a-z/]", "the text version is only words");
        body.Should().NotContain("\n\n\n").And.NotContain("&amp;").And.NotContain("\r");
        body.Split('\n').Where(line => !line.Contains("://")).Should().OnlyContain(line => line.Length <= 80);
    }

    /// <summary>
    /// A reader whose mail shows only text can do everything the HTML offers.
    /// The front page's own link and the friend's ready-made email are the
    /// exceptions: the text gives the friend's link instead.
    /// </summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void Whatever_the_html_links_the_text_links_too(string name)
    {
        var (_, body, html) = All(activity: Featured)[name];

        var links = Links().Matches(html).Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))
            .Where(link => link != Site.Link("/") && !link.StartsWith("mailto:", StringComparison.Ordinal))
            .Distinct().ToArray();

        links.Should().NotBeEmpty().And.AllSatisfy(link => body.Should().Contain(link));
        links.Should().AllSatisfy(link => link.Should().StartWith(Site.BaseUrl, "every link in an email is absolute"));
    }

    [Theory]
    [InlineData("maya okafor")]
    [InlineData("MAYA OKAFOR")]
    public void Every_greeting_puts_a_name_in_its_proper_case(string typed) =>
        All(typed).Values.Should().AllSatisfy(email =>
        {
            email.Body.Should().Contain("Maya Okafor").And.NotContain(typed);
            email.Html.Should().Contain("Maya Okafor").And.NotContain(typed);
        });

    [Theory]
    [InlineData("signed up")]
    [InlineData("reminder")]
    public void Someone_who_is_coming_can_send_it_to_a_friend(string name)
    {
        var (_, body, html) = All()[name];

        html.Should().Contain("href=\"mailto:?subject=").And.Contain(SendToAFriend);
        body.Should().Contain($"{Site.Link(ManyHandsPaths.Activity(Slug))}?src=friend");
    }

    [Theory]
    [InlineData("signed up")]
    [InlineData("promoted")]
    [InlineData("reminder")]
    public void The_activity_can_go_straight_into_a_calendar(string name) =>
        All()[name].Html.Should().Contain($"href=\"{Site.Link(ManyHandsPaths.ActivityCalendar(Slug))}\"")
            .And.Contain(">AUG</td>").And.Contain(">22</td>").And.Contain(">Sat</td>");

    [Fact]
    public void A_featured_activity_brings_its_picture_its_guide_and_its_own_page()
    {
        var (_, body, html) = All(activity: Featured)["signed up"];

        html.Should().Contain("<img src=\"https://example.test/img/banner.jpg\"").And.Contain("alt=\"Come on Saturday\"");
        body.Should().Contain("The Guide:\nhttps://example.test/downloads/guide.pdf").And.Contain("https://example.test/?src=friend");
        All()["signed up"].Html.Should().NotContain("banner.jpg");
    }

    [Fact]
    public void A_title_that_ends_itself_gets_no_second_stop() =>
        All(activity: Flyering with { Title = "Regulate AI Now!!" })["signed up"].Body
            .Should().Contain("You are signed up for Regulate AI Now!! Thank you");

    [Fact]
    public void Nothing_anybody_typed_can_write_html_into_an_email()
    {
        const string nasty = "<b>Maya</b> & \"Co\"";

        All(nasty, Flyering with { Title = nasty, Location = nasty }).Values.Should().AllSatisfy(email => email.Html.Should()
            .Contain("&lt;b&gt;Maya&lt;/b&gt; &amp; &quot;Co&quot;")
            .And.NotContain("<b>Maya"));
    }

    private static EmailContent[] JoiningEmails(string name) => [All(name)["join"], All(name)["nudge"]];

    [GeneratedRegex("href=\"([^\"]+)\"")]
    private static partial Regex Links();
}
