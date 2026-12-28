using System.Net;
using Dapper;
using ManyHands.Core;
using ManyHands.Data;

namespace ManyHands.Tests;

/// <summary>Reading the Partner Tracker sheet's words, and the never-contact rule.</summary>
public sealed class PartnerSheetTests
{
    [Fact]
    public void Text_copied_from_a_sheet_is_tab_separated()
    {
        var rows = DelimitedText.Parse("Organization\tPriority\nIGDA Philly\tB\r\nCode for Philly\tC\n");

        Assert.Equal(3, rows.Count);
        Assert.Equal(["IGDA Philly", "B"], rows[1]);
    }

    [Fact]
    public void A_csv_keeps_commas_and_quotes_inside_quoted_cells()
    {
        var rows = DelimitedText.Parse("Name,Why\n\"Pen & Pencil Club\",\"Press club, open to all; \"\"public\"\" events\"\n");

        Assert.Equal("Press club, open to all; \"public\" events", rows[1][1]);
    }

    [Theory]
    [InlineData("?src=newsguild", "newsguild")]
    [InlineData("src=newsguild", "newsguild")]
    [InlineData("NewsGuild", "newsguild")]
    [InlineData("", null)]
    public void A_tracking_code_cell_gives_the_code(string cell, string? expected) =>
        Assert.Equal(expected, PartnerSheet.Code(cell));

    [Theory]
    [InlineData("AI safety", Audience.AiRisk)]
    [InlineData("EA", Audience.AiRisk)]
    [InlineData("Labor / journalism", Audience.Labor)]
    [InlineData("Creative / tech", Audience.Labor)]
    [InlineData("Campus / library", Audience.Campus)]
    [InlineData("Parents", Audience.Parents)]
    [InlineData("Faith / venue", Audience.Civic)]
    public void A_category_picks_the_template_group(string category, Audience expected) =>
        Assert.Equal(expected, PartnerSheet.AudienceFor(category));

    [Theory]
    [InlineData("PauseAI US", null)]
    [InlineData("pauseai us", null)]
    [InlineData("Someone else", "https://www.pauseai-us.org")]
    public void PauseAI_US_is_never_contacted(string name, string? website) =>
        Assert.True(NeverContact.Matches(name, website));

    [Fact]
    public void Other_organisations_may_be() => Assert.False(NeverContact.Matches("PauseAI (Philly) Meetup group", "https://www.meetup.com/pauseai-philly"));

    [Theory]
    [InlineData("AI Safety Seeding Initiative (campus field-builders)", "AI Safety Seeding Initiative")]
    [InlineData("Pen & Pencil Club", "Pen & Pencil Club")]
    public void A_bare_name_leaves_out_what_is_in_brackets(string name, string bare) =>
        Assert.Equal(bare, PartnerSheet.BareName(name));

    [Theory]
    [InlineData("Info@Example.test; or Discord", "info@example.test")]
    [InlineData("Email a.b+c@mail.example.test.", "a.b+c@mail.example.test")]
    [InlineData("a@example.test, A@example.test", "a@example.test")]
    [InlineData("Contact form on website", "")]
    [InlineData("@phillygroup on Instagram", "")]
    [InlineData(null, "")]
    public void Addresses_are_read_out_of_the_contact_channel(string? channel, string expected) =>
        Assert.Equal(expected, string.Join(' ', PartnerSheet.EmailsIn(channel)));
}

/// <summary>Partners in the CRM: the import, what each partner has brought, and the pages.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PartnerTests(DatabaseFixture db) : IAsyncLifetime
{
    private const string PartnersHeader =
        "Organization\tPriority\tStatus\tCategory\tContact channel\tWhy they fit\tLink\tFound via (org link)\tTracking code\tNotes";

    private PortalFactory _portal = null!;

    private PartnerRepository Partners => new(db.DataSource);

    public Task InitializeAsync()
    {
        _portal = new PortalFactory(db.ConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await _portal.DisposeAsync();

    private static string Unique(string name) => $"{name} {Guid.NewGuid():N}"[..(name.Length + 9)];

    private static string NewCode() => $"t{Guid.NewGuid():N}"[..12];

    private static string PartnerRow(string name, string priority, string category, string code, string link = "https://example.test") =>
        $"{name}\t{priority}\tNot contacted\t{category}\tWebsite\tThey care about AI.\t{link}\tA search\t?src={code}\t";

    private async Task<Guid> OrganizationIdAsync(string name)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<Guid>(
            "SELECT id FROM crm_organizations WHERE lower(name) = lower(@name) AND NOT is_deleted", new { name });
    }

    private async Task<HttpClient> SignedInAsync(VolunteerRole role)
    {
        var volunteer = await TestData.VolunteerAsync(db.DataSource, "Partner Person", role);
        var browser = _portal.Browser();
        await Forms.SignInAsync(browser, db.DataSource, volunteer.Id);
        return browser;
    }

    [Fact]
    public async Task The_sheet_imports_once_and_PauseAI_US_is_refused()
    {
        var guild = Unique("Writers Guild");
        var club = Unique("Safe AI Club");
        var (guildCode, clubCode) = (NewCode(), NewCode());
        var sheet = string.Join('\n', PartnersHeader,
            "PauseAI US\tA\tNot contacted\tAI safety\tContact form\tNational.\thttps://www.pauseai-us.org\tProspectus\t?src=pauseaius\t",
            PartnerRow(guild, "B", "Labor / creative", guildCode),
            PartnerRow(club, "A", "Campus", clubCode));

        var first = await Partners.ImportAsync(sheet, null, null);
        var again = await Partners.ImportAsync(sheet, null, null);

        Assert.Equal(2, first.Added);
        Assert.Equal(["PauseAI US"], first.Refused);
        Assert.Equal(0, again.Added);
        Assert.Equal(2, again.Updated);
        var partner = await Partners.GetPartnerAsync(await OrganizationIdAsync(club));
        Assert.Equal("A", partner!.Priority);
        Assert.Equal(PartnerStage.New, partner.Stage);
        Assert.Equal(Audience.Campus, partner.Audience);
        Assert.Equal(clubCode, partner.TrackingCode);
        Assert.Equal("A search", partner.FoundVia);
        Assert.Equal(Guid.Empty, await OrganizationIdAsync("PauseAI US"));
    }

    [Fact]
    public async Task Importing_again_keeps_what_an_organizer_has_set()
    {
        var name = Unique("Library Freedom");
        var sheet = string.Join('\n', PartnersHeader, PartnerRow(name, "B", "Library network", NewCode()));
        await Partners.ImportAsync(sheet, null, null);
        var id = await OrganizationIdAsync(name);
        var partner = await Partners.GetPartnerAsync(id);
        await Partners.SavePartnerAsync(id, new PartnerFields("A", PartnerStage.Partner, null, Audience.Civic,
            partner!.Category, partner.TrackingCode, partner.ContactChannel, partner.FoundVia, partner.WhyTheyFit));

        await Partners.ImportAsync(sheet, null, null);

        var after = await Partners.GetPartnerAsync(id);
        Assert.Equal(PartnerStage.Partner, after!.Stage);
        Assert.Equal("A", after.Priority);
    }

    [Fact]
    public async Task A_code_another_partner_holds_is_left_off_and_said_so()
    {
        var code = NewCode();
        var (first, second) = (Unique("First Holder"), Unique("Second Claimant"));

        var report = await Partners.ImportAsync(
            string.Join('\n', PartnersHeader, PartnerRow(first, "B", "Civic", code), PartnerRow(second, "B", "Civic", code)), null, null);

        Assert.Equal(2, report.Added);
        Assert.Contains(report.Problems, p => p.Contains(second, StringComparison.Ordinal));
        Assert.Null((await Partners.GetPartnerAsync(await OrganizationIdAsync(second)))!.TrackingCode);
    }

    [Fact]
    public async Task Links_join_organizations_and_keep_a_name_for_anything_else()
    {
        var (club, meetup) = (Unique("Press Club"), Unique("Reporters Meetup"));
        await Partners.ImportAsync(
            string.Join('\n', PartnersHeader, PartnerRow(club, "A", "Venue / journalism", NewCode()), PartnerRow(meetup, "B", "Journalism", NewCode())),
            null, null);
        var links = string.Join('\n', "From\tConnection\tTo\tSource",
            $"{club}\thosts meetups of\t{meetup}\thttps://example.test/a",
            $"{meetup}\ttestified at\tCity Council hearing\thttps://example.test/b",
            "Somebody\tmet\tSomebody else\thttps://example.test/c");

        var report = await Partners.ImportAsync(null, links, null);
        var again = await Partners.ImportAsync(null, links, null);

        Assert.Equal(2, report.LinksAdded);
        Assert.Single(report.Problems);
        Assert.Equal(0, again.LinksAdded);
        var meetupLinks = await Partners.GetLinksAsync(await OrganizationIdAsync(meetup));
        Assert.Contains(meetupLinks, l => !l.Outgoing && l.OtherName == club && l.Connection == "hosts meetups of");
        Assert.Contains(meetupLinks, l => l.Outgoing && l.OtherId is null && l.OtherName == "City Council hearing");
    }

    [Fact]
    public async Task A_partner_counts_who_its_link_brought()
    {
        var code = NewCode();
        var name = Unique("Counting Partner");
        await Partners.ImportAsync(string.Join('\n', PartnersHeader, PartnerRow(name, "B", "Civic", code)), null, null);
        var volunteers = new VolunteerRepository(db.DataSource);
        await volunteers.JoinAsync("Brought One", TestData.NewEmail(), [], source: code);
        var two = Assert.IsType<JoinResult.Ok>(await volunteers.JoinAsync("Brought Two", TestData.NewEmail(), [], source: code));
        await using (var conn = await db.DataSource.OpenConnectionAsync())
            await conn.ExecuteAsync("UPDATE volunteers SET email_verified_at = now() WHERE id = @id", new { id = two.VolunteerId });

        var partner = (await Partners.GetPartnersAsync()).Single(p => p.Name == name);
        var referred = await Partners.GetReferredAsync(code);

        Assert.Equal(2, partner.Members);
        Assert.Equal(1, partner.ConfirmedMembers);
        Assert.Equal(2, referred.Count);
    }

    [Fact]
    public async Task The_goal_counts_confirmed_members_by_what_brought_them()
    {
        var before = await Partners.GetGoalAsync();
        var code = NewCode();
        await Partners.ImportAsync(string.Join('\n', PartnersHeader, PartnerRow(Unique("Goal Partner"), "C", "Civic", code)), null, null);
        var viaPartner = await TestData.VolunteerAsync(db.DataSource, "Via Partner", confirmed: true);
        await using (var conn = await db.DataSource.OpenConnectionAsync())
            await conn.ExecuteAsync("UPDATE volunteers SET source = @code WHERE id = @id", new { code, id = viaPartner.Id });

        var after = await Partners.GetGoalAsync();

        Assert.Equal(before.Confirmed + 1, after.Confirmed);
        Assert.Equal(before.ViaPartners + 1, after.ViaPartners);
    }

    [Fact]
    public async Task Saving_refuses_a_code_that_is_taken_and_PauseAI_US()
    {
        var code = NewCode();
        var (holder, other) = (Unique("Code Holder"), Unique("Code Wanter"));
        await Partners.ImportAsync(
            string.Join('\n', PartnersHeader, PartnerRow(holder, "B", "Civic", code), PartnerRow(other, "B", "Civic", NewCode())), null, null);
        var crm = new CrmRepository(db.DataSource);
        var pause = await crm.CreateOrganizationAsync(
            new OrganizationFields(OrganizationKind.PartnerOrg, "PauseAI US", null, null, null, null, null), null, null);
        var fields = new PartnerFields("B", PartnerStage.New, null, Audience.Civic, null, code, null, null, null);

        Assert.Equal(PartnerSaveResult.CodeTaken, await Partners.SavePartnerAsync(await OrganizationIdAsync(other), fields));
        Assert.Equal(PartnerSaveResult.NeverContact, await Partners.SavePartnerAsync(pause, fields with { TrackingCode = NewCode() }));
    }

    [Theory]
    [InlineData(ManyHandsPaths.TeamPartners)]
    [InlineData(ManyHandsPaths.TeamPartnersBoard)]
    [InlineData(ManyHandsPaths.TeamPartnersImport)]
    [InlineData(Website.Portal.Volunteer.TeamEndpoints.PartnersPath)]
    public async Task A_member_gets_nothing(string path)
    {
        var member = await SignedInAsync(VolunteerRole.Member);

        var response = await member.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task An_organizer_imports_from_the_page_and_sees_the_partners()
    {
        var name = Unique("Pasted Partner");
        var organizer = await SignedInAsync(VolunteerRole.Organizer);

        var result = await Forms.SubmitAsync(organizer, ManyHandsPaths.TeamPartnersImport, "import",
            ("Input.Partners", string.Join('\n', PartnersHeader, PartnerRow(name, "A", "AI safety", NewCode()))));
        var page = await organizer.GetStringAsync(ManyHandsPaths.TeamPartners);

        Assert.Contains("1 added", await result.Content.ReadAsStringAsync());
        Assert.Contains("of 1,000 confirmed members", page);
    }

    [Fact]
    public async Task The_partners_file_defuses_a_name_that_is_a_formula()
    {
        const string formula = "=HYPERLINK(\"https://example.test\")";
        await Partners.ImportAsync(string.Join('\n', PartnersHeader, PartnerRow(formula, "C", "Civic", NewCode())), null, null);
        var organizer = await SignedInAsync(VolunteerRole.Organizer);

        var csv = await organizer.GetStringAsync(Website.Portal.Volunteer.TeamEndpoints.PartnersPath);

        Assert.StartsWith("﻿Organization,Priority,Stage,Owner,", csv);
        Assert.Contains("\"'=HYPERLINK(\"\"https://example.test\"\")\"", csv);
    }

    [Fact]
    public async Task A_partners_page_shows_their_link_and_its_code()
    {
        var code = NewCode();
        var name = Unique("Linked Partner");
        await Partners.ImportAsync(string.Join('\n', PartnersHeader, PartnerRow(name, "A", "AI safety", code)), null, null);
        var organizer = await SignedInAsync(VolunteerRole.Organizer);

        var page = await organizer.GetStringAsync(ManyHandsPaths.TeamPartner(await OrganizationIdAsync(name)));

        Assert.Contains($"/?src={code}", page);
        Assert.Contains("<svg", page);
        Assert.Contains("Find who to write to", page);
    }

    // --- asks --------------------------------------------------------------

    private async Task<Guid> PartnerAsync(string name, string priority = "A", string? code = null)
    {
        await Partners.ImportAsync(string.Join('\n', PartnersHeader, PartnerRow(name, priority, "Civic", code ?? NewCode())), null, null);
        return await OrganizationIdAsync(name);
    }

    private static PartnerEntry Entry(PartnerStep step, Guid? askId = null, NewAsk? ask = null, string? note = null, double daysAgo = 0) =>
        new(step, askId, ask, InteractionKind.Message, note, DateTimeOffset.UtcNow.AddDays(-daysAgo));

    [Fact]
    public async Task Writing_to_a_partner_makes_the_ask_moves_them_on_and_gives_them_an_owner()
    {
        var name = Unique("Written To");
        var id = await PartnerAsync(name);
        var activity = await TestData.ActivityAsync(db.DataSource, title: "City Hall rally");
        var organizer = await TestData.VolunteerAsync(db.DataSource, "Ola Organizer", VolunteerRole.Organizer);

        var result = await Partners.RecordAsync(
            id, Entry(PartnerStep.Wrote, ask: new NewAsk(AskRung.Share, activity), note: "Hello from PhillyPause."), organizer.Id);

        Assert.True(Assert.IsType<RecordResult.Recorded>(result).BecameOwner);
        var ask = Assert.Single(await Partners.GetAsksAsync(id));
        Assert.Equal((EngagementStatus.Outreach, activity), (ask.Status, ask.ActivityId));
        Assert.NotNull(ask.AskedOn);
        var partner = await Partners.GetPartnerAsync(id);
        Assert.Equal((PartnerStage.InTouch, organizer.Id), (partner!.Stage, partner.OwnerId));
        var entry = Assert.Single(await new CrmRepository(db.DataSource).GetTimelineAsync(organizationId: id));
        Assert.Equal(InteractionKind.Message, entry.Kind);
        Assert.Equal("We wrote to them.\n\nHello from PhillyPause.", entry.Body);
        Assert.Equal("Share our link: City Hall rally", entry.EngagementTitle);
    }

    [Fact]
    public async Task A_second_follow_up_is_refused_and_leaves_no_trace()
    {
        var id = await PartnerAsync(Unique("Followed Up"));
        var first = Assert.IsType<RecordResult.Recorded>(
            await Partners.RecordAsync(id, Entry(PartnerStep.Wrote, ask: new NewAsk(AskRung.Share, null), daysAgo: 10), null));
        await Partners.RecordAsync(id, Entry(PartnerStep.FollowedUp, first.AskId, daysAgo: 3), null);

        var again = await Partners.RecordAsync(id, Entry(PartnerStep.FollowedUp, first.AskId), null);

        Assert.IsType<RecordResult.Refused>(again);
        Assert.Equal(2, (await new CrmRepository(db.DataSource).GetTimelineAsync(organizationId: id)).Count);
        Assert.Equal(Show(-3), Assert.Single(await Partners.GetAsksAsync(id)).FollowedUpOn);

        static DateOnly Show(int days) => DateOnly.FromDateTime(LocalTime.ToLocal(DateTimeOffset.UtcNow.AddDays(days)));
    }

    [Fact]
    public async Task A_refused_step_does_not_leave_the_ask_it_would_have_made()
    {
        var id = await PartnerAsync(Unique("Never Asked"));

        var result = await Partners.RecordAsync(id, Entry(PartnerStep.NoReply, ask: new NewAsk(AskRung.Table, null)), null);

        Assert.IsType<RecordResult.Refused>(result);
        Assert.Empty(await Partners.GetAsksAsync(id));
    }

    [Fact]
    public async Task Whose_turn_it_is_follows_the_last_word()
    {
        var id = await PartnerAsync(Unique("Talking To"));
        var ask = Assert.IsType<RecordResult.Recorded>(
            await Partners.RecordAsync(id, Entry(PartnerStep.Wrote, ask: new NewAsk(AskRung.Share, null), daysAgo: 3), null)).AskId;

        await Partners.RecordAsync(id, Entry(PartnerStep.Replied, ask, daysAgo: 2), null);
        var answered = Assert.Single(await Partners.GetAsksAsync(id));
        await Partners.RecordAsync(id, Entry(PartnerStep.Wrote, ask, daysAgo: 1), null);
        var wroteBack = Assert.Single(await Partners.GetAsksAsync(id));

        Assert.Equal((EngagementStatus.Scheduling, false), (answered.Status, answered.TheirTurn));
        Assert.Equal((EngagementStatus.Scheduling, true), (wroteBack.Status, wroteBack.TheirTurn));
    }

    [Fact]
    public async Task An_ask_of_another_partner_cannot_be_moved_from_here()
    {
        var (mine, theirs) = (await PartnerAsync(Unique("Mine")), await PartnerAsync(Unique("Theirs")));
        var ask = await Partners.AddAskAsync(theirs, new NewAsk(AskRung.Share, null));

        Assert.IsType<RecordResult.NotFound>(await Partners.RecordAsync(mine, Entry(PartnerStep.Wrote, ask), null));
        Assert.False(await Partners.CorrectAskAsync(mine, ask!.Value, EngagementStatus.Confirmed));
    }

    [Fact]
    public async Task Planning_the_same_ask_twice_is_one_ask()
    {
        var id = await PartnerAsync(Unique("Planned"));

        var first = await Partners.AddAskAsync(id, new NewAsk(AskRung.Table, null));
        var again = await Partners.AddAskAsync(id, new NewAsk(AskRung.Table, null));

        Assert.NotNull(first);
        Assert.Equal(first, again);
    }

    [Fact]
    public async Task Correcting_an_ask_to_not_asked_clears_its_dates()
    {
        var id = await PartnerAsync(Unique("Corrected"));
        var ask = Assert.IsType<RecordResult.Recorded>(
            await Partners.RecordAsync(id, Entry(PartnerStep.SaidYes, ask: new NewAsk(AskRung.Share, null)), null)).AskId!.Value;

        Assert.True(await Partners.CorrectAskAsync(id, ask, EngagementStatus.Draft));

        var after = Assert.Single(await Partners.GetAsksAsync(id));
        Assert.Equal((EngagementStatus.Draft, null, null), (after.Status, after.AskedOn, after.RepliedOn));
    }

    [Fact]
    public async Task The_board_has_a_card_for_every_partner_worth_asking()
    {
        var (activity, other) = (await TestData.ActivityAsync(db.DataSource), await TestData.ActivityAsync(db.DataSource));
        var code = NewCode();
        var asked = await PartnerAsync(Unique("Board Asked"), code: code);
        var notAsked = await PartnerAsync(Unique("Board Not Asked"));
        var busy = await PartnerAsync(Unique("Board Busy"));
        var leftBe = await PartnerAsync(Unique("Board Left Be"));
        await Partners.RecordAsync(asked, Entry(PartnerStep.Wrote, ask: new NewAsk(AskRung.Share, activity)), null);
        await Partners.RecordAsync(busy, Entry(PartnerStep.Wrote, ask: new NewAsk(AskRung.Table, other)), null);
        await Partners.SavePartnerAsync(leftBe, new PartnerFields("A", PartnerStage.NotNow, null, null, null, null, null, null, null));
        await new SignupRepository(db.DataSource).SignUpAsync(activity, "Came Through", TestData.NewEmail(), [], referral: code);

        var board = await Partners.GetBoardAsync(activity);

        PartnerCard Card(Guid id) => Assert.Single(board, c => c.OrganizationId == id);
        Assert.Equal((EngagementStatus.Outreach, 1), (Card(asked).Status, Card(asked).SignedUp));
        Assert.Equal((EngagementStatus.Draft, null, null), (Card(notAsked).Status, Card(notAsked).Ask, Card(notAsked).Elsewhere));
        Assert.Equal((null, other), (Card(busy).Ask, Card(busy).Elsewhere!.ActivityId));
        Assert.DoesNotContain(board, c => c.OrganizationId == leftBe);
        Assert.DoesNotContain(await Partners.GetBoardAsync(null), c => c.OrganizationId == notAsked);
        Assert.Contains(await Partners.GetEventsAsync(), e => e.Id == activity);
    }

    [Fact]
    public async Task Taking_a_partner_never_takes_one_from_somebody()
    {
        var id = await PartnerAsync(Unique("Taken On"));
        var first = await TestData.VolunteerAsync(db.DataSource, "First Taker", VolunteerRole.Organizer);
        var second = await TestData.VolunteerAsync(db.DataSource, "Second Taker", VolunteerRole.Organizer);

        Assert.True(await Partners.TakeAsync(id, first.Id));
        Assert.False(await Partners.TakeAsync(id, second.Id));

        Assert.Equal("First Taker", (await Partners.GetPartnerAsync(id))!.OwnerName);
    }

    [Fact]
    public async Task Deleting_someone_leaves_their_partners_with_nobody()
    {
        var id = await PartnerAsync(Unique("Orphaned"));
        var owner = await TestData.VolunteerAsync(db.DataSource, "Leaving Organizer", VolunteerRole.Organizer);
        await Partners.TakeAsync(id, owner.Id);

        await new VolunteerDataRepository(db.DataSource).DeleteAsync(owner.Id);

        Assert.Null((await Partners.GetPartnerAsync(id))!.OwnerId);
    }

    [Fact]
    public async Task What_is_asked_of_partners_stays_off_the_pipeline()
    {
        var id = await PartnerAsync(Unique("Off Pipeline"));
        var ask = await Partners.AddAskAsync(id, new NewAsk(AskRung.Share, null));
        var crm = new CrmRepository(db.DataSource);

        Assert.DoesNotContain(await crm.GetEngagementsAsync(), e => e.Id == ask);
        Assert.Equal(id, await Partners.GetPartnerOfAskAsync(ask!.Value));
    }

    // --- the sheet's looser ends -------------------------------------------

    [Fact]
    public async Task A_link_finds_an_organization_whose_name_has_more_in_brackets()
    {
        var (seeding, college) = (Unique("Seeding Initiative"), Unique("Riverside College"));
        await Partners.ImportAsync(string.Join('\n', PartnersHeader,
            PartnerRow($"{seeding} (campus field-builders)", "A", "AI safety", NewCode()),
            PartnerRow($"{college} (AI club)", "B", "Campus", NewCode())), null, null);

        var report = await Partners.ImportAsync(null, $"From\tConnection\tTo\tSource\n{seeding}\tfunds a club at\t{college}\t", null);

        Assert.Equal((1, 0), (report.LinksAdded, report.Problems.Count));
        var link = Assert.Single(await Partners.GetLinksAsync(await OrganizationIdAsync($"{seeding} (campus field-builders)")));
        Assert.Equal((await OrganizationIdAsync($"{college} (AI club)"), PartnerStage.New), (link.OtherId, link.OtherStage));
    }

    [Fact]
    public async Task A_bracketless_name_that_could_be_two_organizations_is_neither()
    {
        var (shared, known) = (Unique("Shared Name"), Unique("Known End"));
        await Partners.ImportAsync(string.Join('\n', PartnersHeader,
            PartnerRow($"{shared} (north)", "A", "Civic", NewCode()), PartnerRow($"{shared} (south)", "A", "Civic", NewCode()),
            PartnerRow(known, "A", "Civic", NewCode())), null, null);

        await Partners.ImportAsync(null, $"From\tConnection\tTo\n{known}\tmeets with\t{shared}", null);

        var link = Assert.Single(await Partners.GetLinksAsync(await OrganizationIdAsync(known)));
        Assert.Equal((null, shared), (link.OtherId, link.OtherName));
    }

    [Fact]
    public async Task A_link_kept_by_name_joins_up_once_its_organization_arrives()
    {
        var (here, later) = (await Named("Already Here"), Unique("Arrives Later"));
        var links = $"From\tConnection\tTo\n{here}\tshares a room with\t{later}";
        await Partners.ImportAsync(null, links, null);
        await PartnerAsync(later);

        var report = await Partners.ImportAsync(null, links, null);

        Assert.Equal(0, report.LinksAdded);
        var link = Assert.Single(await Partners.GetLinksAsync(await OrganizationIdAsync(here)));
        Assert.Equal(await OrganizationIdAsync(later), link.OtherId);

        async Task<string> Named(string name)
        {
            var unique = Unique(name);
            await PartnerAsync(unique);
            return unique;
        }
    }

    [Fact]
    public async Task An_address_in_the_contact_channel_becomes_someone_to_write_to_once()
    {
        var name = Unique("With Address");
        var sheet = $"Organization\tContact channel\n{name}\tHello@Example.test; or their Discord";
        var crm = new CrmRepository(db.DataSource);

        var first = await Partners.ImportAsync(sheet, null, null);
        var contact = Assert.Single(await crm.GetContactsAsync(await OrganizationIdAsync(name)));
        await crm.DeleteContactAsync(contact.Id);
        var again = await Partners.ImportAsync(sheet, null, null);

        Assert.Equal((1, "hello@example.test", PartnerText.GeneralAddress), (first.PeopleAdded, contact.Email, contact.FullName));
        Assert.Equal(0, again.PeopleAdded);
    }

    [Fact]
    public async Task A_sheet_that_says_contacted_brings_the_ask_with_it()
    {
        var name = Unique("Contacted Before");
        var sheet = $"Organization\tStatus\n{name}\tFollowed up";

        await Partners.ImportAsync(sheet, null, null);
        await Partners.ImportAsync(sheet, null, null);

        var id = await OrganizationIdAsync(name);
        Assert.Equal(PartnerStage.InTouch, (await Partners.GetPartnerAsync(id))!.Stage);
        var ask = Assert.Single(await Partners.GetAsksAsync(id));
        Assert.Equal(EngagementStatus.Outreach, ask.Status);
        Assert.NotNull(ask.FollowedUpOn);
    }

    // --- the pages ---------------------------------------------------------

    [Fact]
    public async Task An_organizer_records_a_message_from_the_partners_page()
    {
        var id = await PartnerAsync(Unique("Recorded Partner"));
        var organizer = await SignedInAsync(VolunteerRole.Organizer);
        var path = ManyHandsPaths.TeamPartner(id);

        var sent = await (await Forms.SubmitAsync(organizer, path, "record",
            ("Record.Do", nameof(PartnerStep.Wrote)), ("Record.Rung", nameof(AskRung.Share)), ("Record.How", nameof(InteractionKind.WebForm)),
            ("Record.Note", "Would you share our link?"))).Content.ReadAsStringAsync();

        Assert.Contains("yours to look after now", sent);
        Assert.Contains("Would you share our link?", sent);
        Assert.Contains("I followed up", sent);
        Assert.Contains("Looked after by Partner Person", sent);
        Assert.Contains("In touch", sent);
    }

    [Fact]
    public async Task A_day_still_to_come_cannot_be_recorded()
    {
        var id = await PartnerAsync(Unique("Future Partner"));
        var organizer = await SignedInAsync(VolunteerRole.Organizer);

        var page = await (await Forms.SubmitAsync(organizer, ManyHandsPaths.TeamPartner(id), "record",
            ("Record.Do", nameof(PartnerStep.Wrote)), ("Record.Rung", nameof(AskRung.Share)),
            ("Record.On", DateTime.UtcNow.AddDays(3).ToString("yyyy-MM-dd")))).Content.ReadAsStringAsync();

        Assert.Contains("That day has not come yet.", page);
        Assert.Empty(await Partners.GetAsksAsync(id));
    }

    [Fact]
    public async Task Saving_the_partner_form_keeps_what_recording_changed()
    {
        var name = Unique("Form Partner");
        var id = await PartnerAsync(name);
        var organizer = await SignedInAsync(VolunteerRole.Organizer);

        var page = await (await Forms.SubmitAsync(organizer, ManyHandsPaths.TeamPartner(id), "record",
            ("Record.Do", nameof(PartnerStep.SaidYes)), ("Record.Rung", nameof(AskRung.Share)))).Content.ReadAsStringAsync();

        Assert.Matches("<option value=\"Helping\" selected[^>]*>", page);
    }

    [Fact]
    public async Task The_board_moves_an_ask_and_gives_away_a_partner()
    {
        var activity = await TestData.ActivityAsync(db.DataSource, title: Unique("Board event"));
        var slug = (await Partners.GetEventsAsync()).Single(e => e.Id == activity).Slug;
        var name = Unique("Moved Partner");
        var id = await PartnerAsync(name);
        var ask = Assert.IsType<RecordResult.Recorded>(
            await Partners.RecordAsync(id, Entry(PartnerStep.Wrote, ask: new NewAsk(AskRung.Share, activity)), null)).AskId;
        var organizer = await SignedInAsync(VolunteerRole.Organizer);
        var board = $"{ManyHandsPaths.TeamPartnersBoard}?event={slug}";

        var taken = await (await Forms.SubmitAsync(organizer, board, "board", ("Move.Value", $"take:{id}"))).Content.ReadAsStringAsync();
        await Forms.SubmitAsync(organizer, board, "board", ("Move.Value", $"{id}:{ask}:{PartnerStep.Replied}"));

        Assert.Contains(name, taken);
        Assert.Contains("They are yours now.", taken);
        Assert.Equal(EngagementStatus.Scheduling, Assert.Single(await Partners.GetAsksAsync(id)).Status);
    }

    [Fact]
    public async Task A_partner_and_its_asks_open_at_the_partners_page()
    {
        var id = await PartnerAsync(Unique("One Address"));
        var ask = await Partners.AddAskAsync(id, new NewAsk(AskRung.Share, null));
        var organizer = await SignedInAsync(VolunteerRole.Organizer);

        var fromCrm = await organizer.GetAsync(ManyHandsPaths.CrmOrganization(id));
        var fromTask = await organizer.GetAsync(ManyHandsPaths.CrmEngagement(ask!.Value));

        Assert.EndsWith(ManyHandsPaths.TeamPartner(id), fromCrm.Headers.Location!.ToString());
        Assert.EndsWith(ManyHandsPaths.TeamPartnerAsk(id, ask.Value), fromTask.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await organizer.GetAsync(ManyHandsPaths.TeamPartner(id))).StatusCode);
    }

    [Fact]
    public async Task To_a_member_a_partners_page_does_not_exist()
    {
        var id = await PartnerAsync(Unique("Hidden Partner"));
        var member = await SignedInAsync(VolunteerRole.Member);

        Assert.Equal(HttpStatusCode.NotFound, (await member.GetAsync(ManyHandsPaths.TeamPartner(id))).StatusCode);
    }
}

/// <summary>What 0006 makes of partners the old single status described.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PartnerMigrationTests(DatabaseFixture db)
{
    private const string Script = "0006_partner_asks.sql";

    [Fact]
    public async Task Every_old_status_becomes_a_stage_and_whoever_was_contacted_has_an_ask()
    {
        var name = $"before_{Guid.NewGuid():N}";
        await using (var admin = await db.DataSource.OpenConnectionAsync())
            await admin.ExecuteAsync($"CREATE DATABASE {name}");
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(db.ConnectionString) { Database = name, Pooling = false }.ConnectionString;
        ManyHandsDatabase.Migrate(connection, s => !ManyHandsDatabase.IsSeedScript(s) && !s.EndsWith(Script, StringComparison.Ordinal),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        await using var data = Npgsql.NpgsqlDataSource.Create(connection);
        var contacted = new DateTimeOffset(2026, 12, 1, 17, 0, 0, TimeSpan.Zero);
        await using (var conn = await data.OpenConnectionAsync())
        {
            foreach (var status in Enum.GetValues<OutreachStatus>())
                await conn.ExecuteAsync(
                    "INSERT INTO crm_organizations (kind, name, outreach_status, first_contacted_at) VALUES (0, @name, @status, @at)",
                    new { name = status.ToString(), status = (int)status, at = status == OutreachStatus.Contacted ? contacted : (DateTimeOffset?)null });
            await conn.ExecuteAsync("INSERT INTO crm_organizations (kind, name) VALUES (0, 'An office')");
        }

        ManyHandsDatabase.Migrate(connection, includeSeed: false, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        var partners = (await new PartnerRepository(data).GetPartnersAsync()).ToDictionary(p => p.Name);
        Assert.False(partners.ContainsKey("An office"));
        foreach (var status in Enum.GetValues<OutreachStatus>())
        {
            var partner = partners[status.ToString()];
            Assert.Equal(PartnerSheet.StageFor(status), partner.Stage);
            Assert.Equal(PartnerSheet.AskStatusFor(status), partner.Asks.SingleOrDefault()?.Status);
            Assert.All(partner.Asks, a => Assert.NotNull(a.AskedOn));
        }
        Assert.Equal(new DateOnly(2026, 12, 1), partners[nameof(OutreachStatus.Contacted)].Asks[0].AskedOn);
        Assert.Equal(AskRung.CoHost, partners[nameof(OutreachStatus.CoHosting)].Asks[0].AskRung);
        Assert.NotNull(partners[nameof(OutreachStatus.FollowedUp)].Asks[0].FollowedUpOn);
    }
}
