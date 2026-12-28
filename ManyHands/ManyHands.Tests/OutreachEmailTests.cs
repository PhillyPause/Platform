using Dapper;
using ManyHands.Core;
using ManyHands.Data;
using ManyHands.Data.Email;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ManyHands.Tests;

/// <summary>
/// Outreach mail both ways: threads that hold together however an answer
/// comes back, and a partner's ask that moves with the mail about it.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class OutreachEmailTests(DatabaseFixture db)
{
    private const string Mailbox = "partners@example.test";
    private const string Office = "info@example.test";

    private readonly LiveSender _sender = new();

    private CrmRepository Crm => new(db.DataSource);
    private CrmEmailRepository Emails => new(db.DataSource);
    private PartnerRepository Partners => new(db.DataSource);

    /// <summary>Sends as the live provider does, or fails to when told.</summary>
    private sealed class LiveSender : IEmailSender
    {
        public bool IsLive => true;
        public bool Fails { get; set; }
        public List<OutgoingEmail> Sent { get; } = [];

        public Task<EmailSendResult> SendAsync(OutgoingEmail email, CancellationToken ct = default)
        {
            if (Fails) return Task.FromResult(EmailSendResult.Failure("no"));
            Sent.Add(email);
            return Task.FromResult(EmailSendResult.Success($"re_{Guid.NewGuid():N}"));
        }
    }

    private OutreachEmail Outreach(bool receives = true) => new(
        Emails, Crm, Partners, new VolunteerRepository(db.DataSource), new OutboxRepository(db.DataSource), _sender,
        Options.Create(new EmailOptions
        {
            Provider = "resend", ApiKey = "test-only", OutreachAddress = Mailbox, ReplyToAddress = Office,
            InboundApiKey = receives ? "test-only" : null
        }),
        NullLogger<OutreachEmail>.Instance);

    private static InboundEmail Inbound(
        string from, string? to = null, string? inReplyTo = null, string? messageId = null, string subject = "Re: Hello", string text = "Thanks!") =>
        new(from, [to ?? Mailbox], subject, text, messageId ?? $"<{Guid.NewGuid():N}@mail.example.test>", inReplyTo, DateTimeOffset.UtcNow)
        {
            ProviderId = Guid.NewGuid().ToString()
        };

    /// <summary>A partner with one person to write to, and one ask nobody has made yet.</summary>
    private async Task<(Guid Partner, Guid Contact, string Address, Guid Ask)> PartnerAsync(string? website = null)
    {
        var id = await Crm.CreateOrganizationAsync(
            new OrganizationFields(OrganizationKind.Other, $"Partner {Guid.NewGuid():N}", null, website, null, null, null), null, null);
        await using (var conn = await db.DataSource.OpenConnectionAsync())
            await conn.ExecuteAsync("UPDATE crm_organizations SET stage = 0 WHERE id = @id", new { id });

        var address = TestData.NewEmail();
        var contact = await Crm.SaveContactAsync(null, id, "Jamie Lee", null, address, null, null);
        return (id, contact, address, (await Partners.AddAskAsync(id, new NewAsk(AskRung.Share, null)))!.Value);
    }

    private async Task<Volunteer> OrganizerAsync(string name = "Maya Okafor") =>
        await TestData.VolunteerAsync(db.DataSource, name, VolunteerRole.Organizer);

    private async Task<CrmEmail> SentAsync(OutreachLetter letter) =>
        Assert.IsType<OutreachResult.Sent>(await Outreach().SendAsync(letter)).Email;

    private async Task<PartnerAsk> AskAsync(Guid id) => (await Partners.GetAskAsync(id))!;

    private async Task<int> NewsAsync(Guid emailId)
    {
        await using var conn = await db.DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<int>(
            "SELECT count(*)::int FROM outbox WHERE kind = @kind AND payload->>'emailId' = @id",
            new { kind = OutboxKinds.OutreachNews, id = emailId.ToString() });
    }

    // --- sending -----------------------------------------------------------

    [Fact]
    public async Task Sending_records_the_message_and_puts_it_on_the_timeline()
    {
        var org = await Crm.CreateOrganizationAsync(
            new OrganizationFields(OrganizationKind.CongressionalOffice, $"Office {Guid.NewGuid():N}", null, null, null, "PA", "03"), null, null);

        var sent = await SentAsync(new OutreachLetter(TestData.NewEmail(), "Meeting request", "Hello.", org));

        Assert.Equal(EmailStatus.Sent, sent.Status);
        Assert.StartsWith("<", sent.MessageId);
        Assert.EndsWith("@example.test>", sent.MessageId);
        Assert.Single(await Emails.GetThreadAsync(sent.ConversationId));
        Assert.Equal("Sent: Meeting request", Assert.Single(await Crm.GetTimelineAsync(organizationId: org)).Body);
    }

    [Fact]
    public async Task Writing_to_a_partner_moves_the_ask_and_is_on_the_timeline_once()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var maya = await OrganizerAsync("maya okafor");

        await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask, SentBy: maya.Id));

        Assert.Equal(EngagementStatus.Outreach, (await AskAsync(ask)).Status);
        Assert.Equal(maya.Id, (await Partners.GetPartnerAsync(partner))!.OwnerId);
        var entry = Assert.Single(await Crm.GetTimelineAsync(organizationId: partner));
        Assert.Equal($"We wrote to them.\n\n“Hello”, to {address}", entry.Body);
        Assert.Equal("Jamie Lee", entry.ContactName);
        Assert.Equal("Maya Okafor at PhillyPause", Assert.Single(_sender.Sent).FromName);
    }

    [Fact]
    public async Task There_is_one_follow_up_and_it_stays_in_the_thread()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var first = await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask));
        var followUp = new OutreachLetter(address, "Re: Hello", "Once more.", partner, contact, ask, first.ConversationId);

        var second = await SentAsync(followUp);
        var third = await Outreach().SendAsync(followUp);

        Assert.Equal(first.MessageId, second.InReplyTo);
        Assert.NotNull((await AskAsync(ask)).FollowedUpOn);
        Assert.Contains("one follow-up", Assert.IsType<OutreachResult.Refused>(third).Why);
        Assert.Equal(2, _sender.Sent.Count);
    }

    [Fact]
    public async Task A_form_sent_twice_is_a_message_sent_once()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var letter = new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask, SendId: Guid.NewGuid());

        var first = await SentAsync(letter);
        var again = await SentAsync(letter);

        Assert.Equal(first.Id, again.Id);
        Assert.Single(_sender.Sent);
        Assert.Null((await AskAsync(ask)).FollowedUpOn);
    }

    [Fact]
    public async Task A_message_that_did_not_send_moves_nothing()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        _sender.Fails = true;

        var result = Assert.IsType<OutreachResult.Sent>(
            await Outreach().SendAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask)));

        Assert.True(result.Failed);
        Assert.Equal(EngagementStatus.Draft, (await AskAsync(ask)).Status);
        Assert.Empty(await Crm.GetTimelineAsync(organizationId: partner));
        Assert.Equal(EmailStatus.Failed, Assert.Single(await Emails.GetThreadAsync(result.Email.ConversationId)).Status);
    }

    [Theory]
    [InlineData("someone@pauseai-us.org")]
    [InlineData("Someone <someone@PauseAI-US.org>")]
    public async Task PauseAI_US_is_never_written_to(string address)
    {
        Assert.IsType<OutreachResult.Refused>(await Outreach().SendAsync(new OutreachLetter(address, "Hello", "Hi.")));

        Assert.Empty(_sender.Sent);
    }

    [Fact]
    public async Task An_answer_goes_to_the_conversations_own_address_once_we_receive_mail()
    {
        var sent = await SentAsync(new OutreachLetter(TestData.NewEmail(), "Hello", "Hi."));

        Assert.Equal($"partners+{sent.ConversationId.ToString("N")[..12]}@example.test", Assert.Single(_sender.Sent).ReplyTo);
        Assert.Null(Outreach().AnswersGoTo);
    }

    [Fact]
    public async Task Until_then_an_answer_goes_to_a_mailbox_someone_reads()
    {
        await Outreach(receives: false).SendAsync(new OutreachLetter(TestData.NewEmail(), "Hello", "Hi."));

        Assert.Equal(Office, Assert.Single(_sender.Sent).ReplyTo);
        Assert.Equal(Office, Outreach(receives: false).AnswersGoTo);
    }

    // --- receiving ---------------------------------------------------------

    [Fact]
    public async Task A_reply_naming_our_message_joins_its_thread()
    {
        var address = TestData.NewEmail();
        var sent = await SentAsync(new OutreachLetter(address, "Hello", "Hi."));

        var reply = await Outreach().ReceiveAsync(Inbound($"Jamie <{address}>", inReplyTo: sent.MessageId));

        Assert.Equal(sent.ConversationId, reply!.ConversationId);
    }

    [Fact]
    public async Task A_reply_that_lost_our_message_id_still_finds_the_thread_by_its_sender()
    {
        var address = TestData.NewEmail();
        var sent = await SentAsync(new OutreachLetter(address, "Hello", "Hi."));

        var reply = await Outreach().ReceiveAsync(Inbound(address, inReplyTo: "<a-provider-rewrote-it@example.test>"));

        Assert.Equal(sent.ConversationId, reply!.ConversationId);
    }

    [Fact]
    public async Task An_answer_from_a_colleague_finds_the_partner_and_moves_the_ask()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var maya = await OrganizerAsync();
        await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask, SentBy: maya.Id));

        var reply = await Outreach().ReceiveAsync(Inbound("Sam Ortiz <sam@elsewhere.test>", to: _sender.Sent[0].ReplyTo));

        Assert.Equal((partner, ask, false), (reply!.OrganizationId, reply.EngagementId, reply.NeedsTriage));
        Assert.Equal(EngagementStatus.Scheduling, (await AskAsync(ask)).Status);
        Assert.Equal("They replied.\n\n“Re: Hello”, from sam@elsewhere.test",
            (await Crm.GetTimelineAsync(organizationId: partner)).MaxBy(e => e.OccurredAt)!.Body);
        Assert.Equal(1, await NewsAsync(reply.Id));
    }

    [Fact]
    public async Task An_out_of_office_note_is_kept_and_moves_nothing()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask));

        var note = await Outreach().ReceiveAsync(Inbound(address, to: _sender.Sent[0].ReplyTo, subject: "Automatic reply: Hello") with { IsAutomatic = true });

        Assert.Equal(EngagementStatus.Outreach, (await AskAsync(ask)).Status);
        Assert.Contains(await Crm.GetTimelineAsync(organizationId: partner), e => e.Body == "Automatic reply: Automatic reply: Hello");
        Assert.Equal(0, await NewsAsync(note!.Id));
    }

    [Fact]
    public async Task The_same_message_delivered_twice_counts_once()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var sent = await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask));
        var message = Inbound(address, inReplyTo: sent.MessageId);

        var first = await Outreach().ReceiveAsync(message);
        var second = await Outreach().ReceiveAsync(message with { ProviderId = Guid.NewGuid().ToString() });

        Assert.Equal(first!.Id, second!.Id);
        Assert.Equal(2, (await Emails.GetThreadAsync(sent.ConversationId)).Count);
        Assert.Equal(2, (await Crm.GetTimelineAsync(organizationId: partner)).Count);
        Assert.Equal(1, await NewsAsync(first.Id));
    }

    [Fact]
    public async Task Someone_who_said_no_and_writes_again_has_not_said_yes()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var sent = await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask));
        await Partners.RecordAsync(partner, new PartnerEntry(PartnerStep.SaidNo, ask, null, InteractionKind.Call, null, DateTimeOffset.UtcNow), null);

        await Outreach().ReceiveAsync(Inbound(address, inReplyTo: sent.MessageId, text: "Good luck with it, though."));

        Assert.Equal(EngagementStatus.Declined, (await AskAsync(ask)).Status);
    }

    [Fact]
    public async Task A_partner_who_writes_afresh_is_answering_the_one_thing_we_asked()
    {
        var (partner, _, address, ask) = await PartnerAsync();
        await Partners.RecordAsync(partner, new PartnerEntry(PartnerStep.Wrote, ask, null, InteractionKind.WebForm, null, DateTimeOffset.UtcNow), null);

        await Outreach().ReceiveAsync(Inbound(address, subject: "Your message to us"));

        Assert.Equal(EngagementStatus.Scheduling, (await AskAsync(ask)).Status);
    }

    [Fact]
    public async Task Mail_from_a_stranger_is_kept_for_triage_and_filing_clears_it()
    {
        var (partner, _, _, _) = await PartnerAsync();
        var stranger = TestData.NewEmail();

        var received = await Outreach().ReceiveAsync(Inbound(stranger, subject: "Partnership?"));

        Assert.True(received!.NeedsTriage);
        Assert.Contains(await Emails.GetThreadsAsync(triageOnly: true), t => t.ConversationId == received.ConversationId);

        var contact = await Crm.SaveContactAsync(null, partner, "New Friend", null, stranger, null, null);
        await Emails.TriageAsync(received.ConversationId, contact, partner);

        Assert.DoesNotContain(await Emails.GetThreadsAsync(triageOnly: true), t => t.ConversationId == received.ConversationId);
        Assert.Equal(partner, (await Emails.GetThreadAsync(received.ConversationId)).Single().OrganizationId);
    }

    [Fact]
    public async Task Mail_that_fails_its_domains_checks_is_not_taken_at_its_word()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var sent = await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask));

        var forged = await Outreach().ReceiveAsync(Inbound(address, subject: "Send us money") with { FailsChecks = true });

        Assert.NotEqual(sent.ConversationId, forged!.ConversationId);
        Assert.True(forged.NeedsTriage);
        Assert.Equal(EngagementStatus.Outreach, (await AskAsync(ask)).Status);
    }

    [Fact]
    public async Task Text_postgres_cannot_hold_does_not_stop_a_message()
    {
        var received = await Outreach().ReceiveAsync(Inbound(TestData.NewEmail(), text: "Fine\0 by us"));

        Assert.Equal("Fine by us", received!.BodyText);
    }

    // --- what never arrived ------------------------------------------------

    [Fact]
    public async Task A_first_message_that_bounced_puts_the_ask_back()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var sent = await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask));

        await Outreach().UndeliveredAsync(sent.ProviderMessageId!, "bounced");
        await Outreach().UndeliveredAsync(sent.ProviderMessageId!, "bounced");

        Assert.Equal(EngagementStatus.Draft, (await AskAsync(ask)).Status);
        var kept = await Emails.GetAsync(sent.Id);
        Assert.Equal((EmailStatus.Failed, "bounced"), (kept!.Status, kept.Error));
        Assert.Single(await Crm.GetTimelineAsync(organizationId: partner), e => e.Body.StartsWith("Not delivered:"));
        Assert.Equal(1, await NewsAsync(sent.Id));
    }

    // --- telling whoever is dealing with them -------------------------------

    private async Task<string> NoticeToAsync(Volunteer organizer, Guid emailId)
    {
        await TestData.Dispatcher(db.DataSource).DispatchAsync(TestData.Message(OutboxKinds.OutreachNews, new { emailId }), default);

        await using var conn = await db.DataSource.OpenConnectionAsync();
        return await conn.ExecuteScalarAsync<string>(
            "SELECT subject || E'\n' || body_text FROM email_messages WHERE lower(to_address) = lower(@Email)", new { organizer.Email }) ?? string.Empty;
    }

    [Fact]
    public async Task Whoever_wrote_hears_the_answer_and_not_the_mail_it_quotes()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var maya = await OrganizerAsync();
        var sent = await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask, SentBy: maya.Id));
        var reply = await Outreach().ReceiveAsync(Inbound(
            address, inReplyTo: sent.MessageId, text: "Yes, gladly.\n\nOn Mon, Jan 4, 2027 at 9:12 AM Maya Okafor <partners@example.test> wrote:\n> Hi."));

        var notice = await NoticeToAsync(maya, reply!.Id);

        Assert.Contains("wrote back", notice);
        Assert.Contains("Yes, gladly.", notice);
        Assert.Contains(ManyHandsPaths.InboxThread(sent.ConversationId), notice);
        Assert.DoesNotContain("> Hi.", notice);
    }

    [Fact]
    public async Task Whoever_wrote_hears_that_it_never_arrived()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var maya = await OrganizerAsync();
        var sent = await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask, SentBy: maya.Id));
        await Outreach().UndeliveredAsync(sent.ProviderMessageId!, "bounced");

        Assert.StartsWith("Not delivered: Hello", await NoticeToAsync(maya, sent.Id));
    }

    [Fact]
    public async Task Someone_no_longer_an_organizer_is_not_sent_a_partners_answer()
    {
        var (partner, contact, address, ask) = await PartnerAsync();
        var maya = await OrganizerAsync();
        var sent = await SentAsync(new OutreachLetter(address, "Hello", "Hi.", partner, contact, ask, SentBy: maya.Id));
        var reply = await Outreach().ReceiveAsync(Inbound(address, inReplyTo: sent.MessageId));
        await new VolunteerRepository(db.DataSource).SetRoleAsync(maya.Id, VolunteerRole.Member);

        Assert.Empty(await NoticeToAsync(maya, reply!.Id));
    }

    // --- addresses ---------------------------------------------------------

    [Theory]
    [InlineData("Jamie Lee <jamie@example.test>", "jamie@example.test")]
    [InlineData("\"Lee, Jamie\" <jamie@example.test>", "jamie@example.test")]
    [InlineData("  jamie@example.test  ", "jamie@example.test")]
    public void A_display_name_is_stripped_to_the_address(string from, string expected) =>
        Assert.Equal(expected, OutreachEmail.SenderAddress(from));

    [Theory]
    [InlineData("partners+0123456789ab@example.test", "0123456789ab")]
    [InlineData("PhillyPause <Partners+0123456789AB@Example.test>", "0123456789ab")]
    [InlineData("partners@example.test", null)]
    [InlineData("partners+0123456789ab@elsewhere.test", null)]
    [InlineData("partners+0123@example.test", null)]
    [InlineData("partners+'; DROP TABL@example.test", null)]
    public void A_conversation_is_read_out_of_our_address_and_no_other(string address, string? token) =>
        Assert.Equal(token, OutreachEmail.TokenIn(address, Mailbox));

    [Fact]
    public void Outgoing_mail_carries_the_threading_headers()
    {
        var headers = ResendEmailSender.BuildHeaders(new OutgoingEmail(
            "to@example.test", "Re: Hello", "Hi.", MessageId: "<ours@example.test>", InReplyTo: "<theirs@example.test>"))!;

        Assert.Equal("<ours@example.test>", headers["Message-ID"]);
        Assert.Equal("<theirs@example.test>", headers["In-Reply-To"]);
        Assert.Equal("<theirs@example.test>", headers["References"]);
    }

    [Theory]
    [InlineData("Maya Okafor at PhillyPause", "Maya Okafor at PhillyPause <a@example.test>")]
    [InlineData("Okafor, Maya", "\"Okafor, Maya\" <a@example.test>")]
    [InlineData("Maya \"M\" O.", "\"Maya \\\"M\\\" O.\" <a@example.test>")]
    [InlineData("Maya\r\nBcc: everyone", "\"MayaBcc: everyone\" <a@example.test>")]
    [InlineData(null, "a@example.test")]
    public void A_name_goes_with_the_address_and_cannot_break_out_of_it(string? name, string expected) =>
        Assert.Equal(expected, ResendEmailSender.Named(name, "a@example.test"));
}
