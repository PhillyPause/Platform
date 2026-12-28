using Dapper;
using ManyHands.Core;
using ManyHands.Data;
using ManyHands.Data.Email;
using ManyHands.Data.Workers;
using Microsoft.Extensions.Logging.Abstractions;

namespace ManyHands.Tests;

/// <summary>What goes in an organizer's Monday email, and whose it is.</summary>
public sealed class PartnerWeekTests
{
    private const string Rally = "city-hall-rally";

    private static readonly DateOnly Today = new(2027, 1, 11);
    private static readonly DateTimeOffset Now = new(2027, 1, 11, 14, 0, 0, TimeSpan.Zero);
    private static readonly Guid Reader = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();
    private static readonly Guid Demoted = Guid.NewGuid();
    private static readonly HashSet<Guid> Organizers = [Reader, Other];

    private static readonly PartnerEvent About = new(Guid.NewGuid(), "City Hall rally", Rally, Now.AddDays(19));

    private static PartnerAsk Ask(EngagementStatus status, DateOnly? asked = null, DateOnly? followedUp = null, Guid? activity = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), AskRung.Share, status, activity, null, null, asked, followedUp, null, TheirTurn: false);

    private static PartnerSummary Partner(string name, Guid? owner, params PartnerAsk[] asks) =>
        new(Guid.NewGuid(), name, "A", PartnerStage.InTouch, owner, null, null, null, null, null, People: 1, 0, 0, null) { Asks = asks };

    private static PartnerCard Card(Guid? owner, EngagementStatus? status, PartnerAsk? elsewhere = null) =>
        new(Guid.NewGuid(), "Partner", "A", PartnerStage.InTouch, owner, null, null, People: 1, SignedUp: 0)
        {
            Ask = status is { } s ? Ask(s) : null,
            Elsewhere = elsewhere
        };

    private static PartnerWeek Week(
        PartnerSummary[]? partners = null, ClosedAsk[]? closed = null, PartnerEvent? about = null, PartnerCard[]? board = null) =>
        PartnerWeek.For(Reader, Organizers, partners ?? [], closed ?? [], about, about is null ? null : Today.AddDays(19), board ?? [], Today);

    [Fact]
    public void Your_list_is_what_is_due_and_what_falls_due_this_week_the_due_first()
    {
        var week = Week(
        [
            Partner("Next week", Reader, Ask(EngagementStatus.Outreach, asked: Today)),
            Partner("On Thursday", Reader, Ask(EngagementStatus.Outreach, asked: Today.AddDays(-4))),
            Partner("Answered", Reader, Ask(EngagementStatus.Scheduling)),
            Partner("Followed up", Reader, Ask(EngagementStatus.Outreach, asked: Today.AddDays(-10), followedUp: Today.AddDays(-3))),
            Partner("Not asked", Reader)
        ]);

        Assert.Equal(["Answered", "On Thursday"], week.Yours.Select(i => i.Name));
    }

    [Fact]
    public void Another_organizers_partners_are_not_yours_and_one_nobody_can_act_on_is_nobodys()
    {
        var week = Week(
        [
            Partner("Theirs", Other, Ask(EngagementStatus.Scheduling)),
            Partner("Unowned", null, Ask(EngagementStatus.Scheduling)),
            Partner("Left behind", Demoted, Ask(EngagementStatus.Scheduling))
        ]);

        Assert.Empty(week.Yours);
        Assert.Equal(["Unowned", "Left behind"], week.Nobodys.Select(i => i.Name));
    }

    [Fact]
    public void What_closed_is_told_to_whoever_had_it()
    {
        ClosedAsk Closed(string name, Guid? owner) => new(Guid.NewGuid(), Guid.NewGuid(), name, owner, AskRung.Share, null);

        var week = Week(closed: [Closed("Mine", Reader), Closed("Theirs", Other), Closed("Nobody's", null)]);

        Assert.Equal(["Mine", "Nobody's"], week.Closed.Select(c => c.Name));
    }

    [Fact]
    public void The_event_counts_what_is_left_to_ask()
    {
        var week = Week(about: About, board:
        [
            Card(Reader, EngagementStatus.Outreach),
            Card(Reader, null),
            // Still busy with another ask: one at a time, so not to be asked yet.
            Card(Reader, null, elsewhere: Ask(EngagementStatus.Outreach)),
            Card(Other, EngagementStatus.Confirmed),
            Card(null, null)
        ]);

        Assert.Equal(new PartnerTotals(Partners: 5, Asked: 2, SaidYes: 1, SignedUp: 0), week.Event!.Totals);
        Assert.Equal((1, 1), (week.Event.YoursToAsk, week.Event.Nobodys));
    }

    [Fact]
    public void With_nothing_due_nothing_closed_and_no_event_there_is_no_email()
    {
        Assert.True(Week([Partner("Quiet", Reader), Partner("Done", Reader, Ask(EngagementStatus.Completed))]).IsEmpty);
        Assert.True(Week(about: About, board: []).IsEmpty);
        Assert.False(Week(about: About, board: [Card(null, null)]).IsEmpty);
    }

    [Fact]
    public void An_ordinary_event_is_not_reported_on_until_partners_are_asked_about_it()
    {
        var tabling = new PartnerEvent(Guid.NewGuid(), "Saturday tabling", "saturday-tabling", Now.AddDays(5));
        var over = About with { StartsAt = Now.AddDays(-1) };

        Assert.Null(PartnerWeek.EventFor([tabling, over], [], [Rally], Now));
        Assert.Equal(tabling, PartnerWeek.EventFor(
            [tabling, over], [Partner("Asked", Reader, Ask(EngagementStatus.Outreach, activity: tabling.Id))], [Rally], Now));
        Assert.Equal(About, PartnerWeek.EventFor(
            [tabling, About], [Partner("Asked", Reader, Ask(EngagementStatus.Outreach, activity: tabling.Id))], [Rally], Now));
    }
}

/// <summary>The sweep against real Postgres: closing what nobody answered, and one Monday email each.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PartnerWorkerTests(DatabaseFixture db)
{
    // Nine in the morning in Philadelphia, and Mondays no real clock is near.
    private static readonly DateTimeOffset MondayAtNine = new(2020, 1, 6, 14, 0, 0, TimeSpan.Zero);

    private PartnerRepository Partners => new(db.DataSource);
    private CrmRepository Crm => new(db.DataSource);

    private PartnerWorker Worker() => new(Partners, new NotificationQueries(db.DataSource), NullLogger<PartnerWorker>.Instance);

    private async Task<Guid> PartnerAsync(string name, Guid? owner = null)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<Guid>(
            "INSERT INTO crm_organizations (name, kind, stage, owner_id) VALUES (@name, 0, 1, @owner) RETURNING id",
            new { name = $"{name} {Guid.NewGuid():N}", owner });
    }

    /// <summary>An ask made some days ago, and followed up on some days ago if it was.</summary>
    private async Task<Guid> AskAsync(Guid partner, double askedDaysAgo, double? followedUpDaysAgo = null, Guid? activity = null)
    {
        var ask = Assert.IsType<RecordResult.Recorded>(await Partners.RecordAsync(
            partner, Entry(PartnerStep.Wrote, askedDaysAgo) with { NewAsk = new NewAsk(AskRung.Share, activity) }, null)).AskId!.Value;
        if (followedUpDaysAgo is { } days)
            Assert.IsType<RecordResult.Recorded>(await Partners.RecordAsync(partner, Entry(PartnerStep.FollowedUp, days) with { AskId = ask }, null));
        return ask;
    }

    private static PartnerEntry Entry(PartnerStep step, double daysAgo = 0) =>
        new(step, null, null, InteractionKind.Email, null, DateTimeOffset.UtcNow.AddDays(-daysAgo));

    private async Task<EngagementStatus> StatusAsync(Guid ask) => (await Partners.GetAskAsync(ask))!.Status;

    private Task<int> QueuedAsync(Volunteer volunteer) =>
        TestData.CountOutboxForVolunteerAsync(db.DataSource, OutboxKinds.PartnersMonday, volunteer.Id);

    private static string Today => LocalTime.Day(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd");

    private Task SendMondayAsync(Guid volunteerId, string on) => TestData.Dispatcher(db.DataSource).DispatchAsync(
        TestData.Message(OutboxKinds.PartnersMonday, new { volunteerId, on }), CancellationToken.None);

    [Fact]
    public async Task An_ask_closes_a_week_after_its_follow_up_and_says_why()
    {
        var (quiet, waiting) = (await PartnerAsync("Quiet"), await PartnerAsync("Waiting"));
        var silent = await AskAsync(quiet, askedDaysAgo: 14, followedUpDaysAgo: 7);
        var recent = await AskAsync(waiting, askedDaysAgo: 13, followedUpDaysAgo: 6);
        var notFollowedUp = await AskAsync(await PartnerAsync("Never chased"), askedDaysAgo: 40);

        await Worker().SweepAsync(DateTimeOffset.UtcNow);
        await Worker().SweepAsync(DateTimeOffset.UtcNow);

        Assert.Equal(EngagementStatus.NoReply, await StatusAsync(silent));
        Assert.Equal(EngagementStatus.Outreach, await StatusAsync(recent));
        Assert.Equal(EngagementStatus.Outreach, await StatusAsync(notFollowedUp));
        var closing = Assert.Single(await Crm.GetTimelineAsync(organizationId: quiet), e => e.Kind == InteractionKind.Note);
        Assert.Equal("No reply, so this is closed.\n\nA week has passed since the follow-up.", closing.Body);
        Assert.Contains(await Partners.GetClosedByItselfAsync(DateTimeOffset.UtcNow.AddDays(-1)), c => c.PartnerId == quiet);
        Assert.Equal(PartnerStage.InTouch, (await Partners.GetPartnerAsync(quiet))!.Stage);
    }

    [Fact]
    public async Task An_unanswered_ask_closes_once_its_event_is_over()
    {
        var past = await TestData.ActivityAsync(db.DataSource, "Last week's rally", startsInHours: -72);
        var ahead = await TestData.ActivityAsync(db.DataSource, "Next month's rally", startsInHours: 720);
        var partner = await PartnerAsync("Asked too late");
        var over = await AskAsync(partner, askedDaysAgo: 5, activity: past);
        var open = await AskAsync(await PartnerAsync("Asked in time"), askedDaysAgo: 5, activity: ahead);

        await Worker().SweepAsync(DateTimeOffset.UtcNow);

        Assert.Equal(EngagementStatus.NoReply, await StatusAsync(over));
        Assert.Equal(EngagementStatus.Outreach, await StatusAsync(open));
        Assert.Contains(await Crm.GetTimelineAsync(organizationId: partner), e => e.Body.EndsWith("The event is over.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_answer_after_it_closed_opens_it_again_for_good()
    {
        var partner = await PartnerAsync("Late answer");
        var ask = await AskAsync(partner, askedDaysAgo: 20, followedUpDaysAgo: 10);
        await Worker().SweepAsync(DateTimeOffset.UtcNow);

        await Partners.RecordAsync(partner, Entry(PartnerStep.Replied) with { AskId = ask }, null);
        await Worker().SweepAsync(DateTimeOffset.UtcNow);

        Assert.Equal(EngagementStatus.Scheduling, await StatusAsync(ask));
        Assert.DoesNotContain(await Partners.GetClosedByItselfAsync(DateTimeOffset.UtcNow.AddDays(-1)), c => c.PartnerId == partner);
    }

    [Theory]
    [InlineData("2027-01-04T13:59:00Z", false)] // 8:59 on Monday
    [InlineData("2027-01-04T14:00:00Z", true)]
    [InlineData("2027-01-04T16:59:00Z", true)]
    [InlineData("2027-01-04T17:00:00Z", false)] // noon
    [InlineData("2027-01-05T14:00:00Z", false)] // Tuesday
    [InlineData("2027-07-05T13:00:00Z", true)]  // 9:00 in summer time
    [InlineData("2027-07-05T12:59:00Z", false)]
    public void Monday_morning_is_nine_to_noon_in_Philadelphia(string utc, bool expected) =>
        Assert.Equal(expected, PartnerWorker.IsMondayMorning(
            DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public async Task Each_organizer_who_takes_email_is_queued_one_a_week()
    {
        var organizer = await TestData.VolunteerAsync(db.DataSource, "Ola Organizer", VolunteerRole.Organizer);
        var admin = await TestData.VolunteerAsync(db.DataSource, "Ada Admin", VolunteerRole.Admin);
        var member = await TestData.VolunteerAsync(db.DataSource, "Mo Member");
        var optedOut = await TestData.VolunteerAsync(db.DataSource, "Una Unsubscribed", VolunteerRole.Organizer);
        await new VolunteerRepository(db.DataSource).UnsubscribeByCommsKeyAsync(optedOut.CommsKey);

        await Worker().SweepAsync(MondayAtNine.AddHours(-1));
        Assert.Equal(0, await QueuedAsync(organizer));

        await Worker().SweepAsync(MondayAtNine);
        await Worker().SweepAsync(MondayAtNine.AddMinutes(5));
        Assert.Equal((1, 1, 0, 0),
            (await QueuedAsync(organizer), await QueuedAsync(admin), await QueuedAsync(member), await QueuedAsync(optedOut)));

        await Worker().SweepAsync(MondayAtNine.AddDays(7));
        Assert.Equal(2, await QueuedAsync(organizer));
    }

    [Fact]
    public async Task The_email_lists_your_partners_and_not_somebody_elses()
    {
        var mine = await TestData.VolunteerAsync(db.DataSource, "Ola Organizer", VolunteerRole.Organizer);
        var other = await TestData.VolunteerAsync(db.DataSource, "Otto Other", VolunteerRole.Organizer);
        var (yours, theirs) = (await PartnerAsync("Yours", mine.Id), await PartnerAsync("Theirs", other.Id));
        await AskAsync(yours, askedDaysAgo: 8);
        await AskAsync(theirs, askedDaysAgo: 8);

        await SendMondayAsync(mine.Id, Today);

        await using var conn = await db.DataSource.OpenConnectionAsync();
        var body = await conn.QuerySingleAsync<string>("SELECT body_text FROM email_messages WHERE to_address = @Email", new { mine.Email });
        Assert.Contains("Yours this week", body);
        Assert.Contains(ManyHandsPaths.TeamPartner(yours), body);
        Assert.Contains("Follow up now", body);
        Assert.DoesNotContain(ManyHandsPaths.TeamPartner(theirs), body);
        Assert.Equal(["Partners this week: 1 to do"], await TestData.SubjectsSentToAsync(db.DataSource, mine.Email!));
    }

    /// <summary>From the partner's own page a reply would be about something new, and the closed ask would stay closed.</summary>
    [Fact]
    public async Task What_closed_links_to_the_ask_where_a_late_reply_is_recorded()
    {
        var organizer = await TestData.VolunteerAsync(db.DataSource, "Ola Organizer", VolunteerRole.Organizer);
        var partner = await PartnerAsync("Went quiet", organizer.Id);
        var ask = await AskAsync(partner, askedDaysAgo: 14, followedUpDaysAgo: 7);
        await Worker().SweepAsync(DateTimeOffset.UtcNow);

        await SendMondayAsync(organizer.Id, Today);

        await using var conn = await db.DataSource.OpenConnectionAsync();
        var body = await conn.QuerySingleAsync<string>("SELECT body_text FROM email_messages WHERE to_address = @Email", new { organizer.Email });
        Assert.Contains("Closed, with no reply", body);
        Assert.Contains(ManyHandsPaths.TeamPartnerAsk(partner, ask), body);
    }

    [Fact]
    public async Task Nothing_goes_out_late_or_to_someone_who_is_no_longer_an_organizer()
    {
        var organizer = await TestData.VolunteerAsync(db.DataSource, "Ola Organizer", VolunteerRole.Organizer);
        var member = await TestData.VolunteerAsync(db.DataSource, "Mo Member");
        await AskAsync(await PartnerAsync("Due", organizer.Id), askedDaysAgo: 8);
        await AskAsync(await PartnerAsync("Left behind", member.Id), askedDaysAgo: 8);

        await SendMondayAsync(organizer.Id, "2020-01-06");
        await SendMondayAsync(member.Id, Today);

        Assert.Empty(await TestData.SubjectsSentToAsync(db.DataSource, organizer.Email!));
        Assert.Empty(await TestData.SubjectsSentToAsync(db.DataSource, member.Email!));
    }
}
