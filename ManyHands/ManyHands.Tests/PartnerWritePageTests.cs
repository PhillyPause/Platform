using System.Net;
using Dapper;
using ManyHands.Core;
using ManyHands.Data;

namespace ManyHands.Tests;

/// <summary>Writing to a partner from the site: the letter, the two ways out, and what each records.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PartnerWritePageTests(DatabaseFixture db) : IAsyncLifetime
{
    private const string Finished = "All of this is written by hand.";

    private PortalFactory _portal = null!;

    private CrmRepository Crm => new(db.DataSource);
    private CrmEmailRepository Emails => new(db.DataSource);
    private PartnerRepository Partners => new(db.DataSource);

    public Task InitializeAsync()
    {
        _portal = new PortalFactory(db.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _portal.DisposeAsync();

    private async Task<HttpClient> SignedInAsync(VolunteerRole role = VolunteerRole.Organizer)
    {
        var browser = _portal.Browser();
        await Forms.SignInAsync(browser, db.DataSource, (await TestData.VolunteerAsync(db.DataSource, "Maya Okafor", role)).Id);
        return browser;
    }

    private async Task<(Guid Id, Guid? Contact)> PartnerAsync(bool withAddress = true)
    {
        var id = await Crm.CreateOrganizationAsync(
            new OrganizationFields(OrganizationKind.Other, $"Partner {Guid.NewGuid():N}", null, "https://partner.example.test", null, null, null), null, null);
        await using (var conn = await db.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync("UPDATE crm_organizations SET stage = 0, tracking_code = @code WHERE id = @id",
                new { id, code = $"t{Guid.NewGuid():N}"[..12] });
        }

        return (id, withAddress ? await Crm.SaveContactAsync(null, id, "Jamie Lee", null, TestData.NewEmail(), null, null) : null);
    }

    private static string Write(Guid id, string rest = "") => $"{ManyHandsPaths.TeamPartnerWrite(id)}?rung={AskRung.Share}&event=none{rest}";

    private static (string, string)[] Letter(string action, string body = Finished, Guid? sendId = null, EngagementStatus writtenAt = EngagementStatus.Draft) =>
    [
        ("Letter.Do", action), ("Letter.Subject", "Hello"), ("Letter.Body", body), ("Letter.How", nameof(InteractionKind.WebForm)),
        ("Letter.SendId", (sendId ?? Guid.NewGuid()).ToString()), ("Letter.WrittenAt", writtenAt.ToString())
    ];

    [Fact]
    public async Task The_letter_is_there_to_start_from_with_their_link_in_it()
    {
        var activity = await TestData.ActivityAsync(db.DataSource, title: $"Rally {Guid.NewGuid():N}");
        var slug = (await Partners.GetEventsAsync()).Single(e => e.Id == activity).Slug;
        var (id, _) = await PartnerAsync();
        var code = (await Partners.GetPartnerAsync(id))!.TrackingCode;

        var page = WebUtility.HtmlDecode(await (await SignedInAsync()).GetStringAsync(ManyHandsPaths.TeamPartnerWrite(id, eventSlug: slug)));

        Assert.Contains("Hi Jamie,", page);
        Assert.Contains(", Clark Park).", page);
        Assert.Contains($"{ManyHandsPaths.Activity(slug)}?src={code}", page);
        Assert.Contains("Maya Okafor\nPhillyPause", page.ReplaceLineEndings("\n"));
        Assert.Contains("Send it", page);
    }

    [Fact]
    public async Task Sending_moves_the_ask_and_goes_back_to_it()
    {
        var (id, _) = await PartnerAsync();
        var organizer = await SignedInAsync();

        var sent = await Forms.SubmitAsync(organizer, Write(id), "letter", Letter("send"));

        Assert.Equal(HttpStatusCode.Redirect, sent.StatusCode);
        var ask = Assert.Single(await Partners.GetAsksAsync(id));
        Assert.Equal(EngagementStatus.Outreach, ask.Status);
        Assert.Contains(ask.Id.ToString(), sent.Headers.Location!.ToString());
        var page = await organizer.GetStringAsync(sent.Headers.Location);
        Assert.Contains("Sent, and recorded.", page);
        Assert.DoesNotContain("Write the follow-up", page);
    }

    [Fact]
    public async Task A_letter_with_a_bracket_left_does_not_go_and_asks_nothing()
    {
        var (id, _) = await PartnerAsync();

        var page = await (await Forms.SubmitAsync(await SignedInAsync(), Write(id), "letter", Letter("send", "Hi, [something specific]."))).Content.ReadAsStringAsync();

        Assert.Contains("Fill in or take out what is in brackets first: [something specific]", page);
        Assert.Empty(await Emails.GetForOrganizationAsync(id));
        Assert.Empty(await Partners.GetAsksAsync(id));
    }

    [Fact]
    public async Task With_nobody_to_email_it_is_copied_out_and_marked_as_sent()
    {
        var (id, _) = await PartnerAsync(withAddress: false);
        var organizer = await SignedInAsync();

        var page = await organizer.GetStringAsync(Write(id));
        await Forms.SubmitAsync(organizer, Write(id), "letter", Letter("by-hand"));

        Assert.DoesNotContain("Send it<", page);
        Assert.Contains("Copy it and open their site", page);
        Assert.Equal(EngagementStatus.Outreach, Assert.Single(await Partners.GetAsksAsync(id)).Status);
        var entry = Assert.Single(await Crm.GetTimelineAsync(organizationId: id));
        Assert.Equal((InteractionKind.WebForm, $"We wrote to them.\n\n{Finished}"), (entry.Kind, entry.Body));
    }

    [Theory]
    [InlineData("send")]
    [InlineData("by-hand")]
    public async Task Pressing_twice_is_not_a_follow_up(string action)
    {
        var (id, _) = await PartnerAsync();
        var organizer = await SignedInAsync();
        var letter = Letter(action, sendId: Guid.NewGuid());

        await Forms.SubmitAsync(organizer, Write(id), "letter", letter);
        await Forms.SubmitAsync(organizer, Write(id), "letter", letter);

        Assert.Null(Assert.Single(await Partners.GetAsksAsync(id)).FollowedUpOn);
        Assert.Single(await Crm.GetTimelineAsync(organizationId: id));
        Assert.Equal(action == "send" ? 1 : 0, (await Emails.GetForOrganizationAsync(id)).Count);
    }

    [Fact]
    public async Task After_the_one_follow_up_there_is_nothing_more_to_write()
    {
        var (id, _) = await PartnerAsync();
        var organizer = await SignedInAsync();
        await Forms.SubmitAsync(organizer, Write(id), "letter", Letter("send"));
        var ask = Assert.Single(await Partners.GetAsksAsync(id));
        var again = ManyHandsPaths.TeamPartnerWrite(id, ask.Id);

        var followUp = WebUtility.HtmlDecode(await organizer.GetStringAsync(again));
        await Forms.SubmitAsync(organizer, again, "letter", Letter("send", writtenAt: EngagementStatus.Outreach));
        var after = await organizer.GetStringAsync(again);

        Assert.Contains("Following up once", followUp);
        Assert.Contains("value=\"Re: Hello\"", followUp);
        Assert.Contains("one follow-up", after);
        Assert.DoesNotContain("Letter.Body", after);
        Assert.Single((await Emails.GetForOrganizationAsync(id)).Select(e => e.ConversationId).Distinct());
    }

    [Fact]
    public async Task The_follow_up_is_offered_a_week_later()
    {
        var (id, _) = await PartnerAsync();
        await Partners.RecordAsync(id, new PartnerEntry(
            PartnerStep.Wrote, null, new NewAsk(AskRung.Share, null), InteractionKind.Email, null, DateTimeOffset.UtcNow.AddDays(-8)), null);

        Assert.Contains("Write the follow-up", await (await SignedInAsync()).GetStringAsync(ManyHandsPaths.TeamPartner(id)));
    }

    [Fact]
    public async Task A_partners_person_in_the_inbox_opens_the_partners_letter()
    {
        var (id, contact) = await PartnerAsync();

        var response = await (await SignedInAsync()).GetAsync($"{ManyHandsPaths.InboxCompose}?contact={contact}");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains(ManyHandsPaths.TeamPartnerWrite(id), response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task A_reply_from_the_thread_goes_to_whoever_wrote_last()
    {
        var (id, _) = await PartnerAsync();
        var organizer = await SignedInAsync();
        await Forms.SubmitAsync(organizer, Write(id), "letter", Letter("send"));
        var sent = Assert.Single(await Emails.GetForOrganizationAsync(id));
        await Emails.RecordAsync(sent with
        {
            Direction = EmailDirection.Inbound, FromAddress = "Sam Ortiz <sam@elsewhere.test>", ToAddress = sent.FromAddress, ContactId = null,
            Subject = "Re: Hello", BodyText = "I can help.\n\n> Hello", MessageId = $"<{Guid.NewGuid():N}@elsewhere.test>", OccurredAt = DateTimeOffset.UtcNow.AddSeconds(5)
        });
        var thread = ManyHandsPaths.InboxThread(sent.ConversationId);

        var page = await organizer.GetStringAsync(thread);
        await Forms.SubmitAsync(organizer, thread, "reply", ("Reply.Body", "Thank you."), ("Reply.SendId", Guid.NewGuid().ToString()));

        Assert.Contains("What it answers", page);
        Assert.Contains(await Emails.GetThreadAsync(sent.ConversationId), m => m is { ToAddress: "sam@elsewhere.test", BodyText: "Thank you." });
    }

    [Fact]
    public async Task The_templates_page_has_the_posts_to_copy()
    {
        var page = await (await SignedInAsync()).GetStringAsync(ManyHandsPaths.InboxTemplates);

        Assert.Contains("Copy the post", page);
        Assert.Contains("src=reddit", page);
    }

    [Fact]
    public async Task To_a_member_the_page_does_not_exist() =>
        Assert.NotEqual(HttpStatusCode.OK,
            (await (await SignedInAsync(VolunteerRole.Member)).GetAsync(ManyHandsPaths.TeamPartnerWrite((await PartnerAsync()).Id))).StatusCode);
}
