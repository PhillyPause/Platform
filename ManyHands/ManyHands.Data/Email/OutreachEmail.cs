using ManyHands.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ManyHands.Data.Email;

/// <summary>A message that came in for us.</summary>
/// <param name="From">Their address, with their name if it came with one.</param>
/// <param name="Recipients">Every address it was sent to, ours among them.</param>
public sealed record InboundEmail(
    string From,
    IReadOnlyList<string> Recipients,
    string Subject,
    string TextBody,
    string? MessageId,
    string? InReplyTo,
    DateTimeOffset? ReceivedAt)
{
    /// <summary>The provider's own id for it, so it is fetched once.</summary>
    public string? ProviderId { get; init; }

    /// <summary>An out-of-office note or the like: kept, but nobody has answered us.</summary>
    public bool IsAutomatic { get; init; }

    /// <summary>It fails the checks its own domain publishes, so it may not be from who it says.</summary>
    public bool FailsChecks { get; init; }
}

/// <summary>A message to send.</summary>
/// <param name="EngagementId">What it is about. When that is a partner's ask, sending moves the ask.</param>
/// <param name="ConversationId">The conversation it continues; null starts one.</param>
/// <param name="SendId">Names this one message, so a form sent twice is a message sent once.</param>
public sealed record OutreachLetter(
    string To,
    string Subject,
    string Body,
    Guid? OrganizationId = null,
    Guid? ContactId = null,
    Guid? EngagementId = null,
    Guid? ConversationId = null,
    Guid? SentBy = null,
    Guid? SendId = null);

public abstract record OutreachResult
{
    private OutreachResult() { }

    /// <summary>It went, or was tried: <see cref="CrmEmail.Status"/> says which.</summary>
    public sealed record Sent(CrmEmail Email) : OutreachResult
    {
        public bool Failed => Email.Status == EmailStatus.Failed;
    }

    /// <summary>Nothing was sent. <paramref name="Why"/> is for the organizer to read.</summary>
    public sealed record Refused(string Why) : OutreachResult;
}

/// <summary>
/// Sending and receiving outreach mail: to offices, venues, partners and the
/// press. Every message is recorded before it leaves and as soon as it
/// arrives, so a thread is whole whether or not the person who started it is
/// still around. Mail about a partner's ask moves the ask as recording it by
/// hand would, under the same rules (<see cref="PartnerRules"/>).
/// </summary>
public sealed class OutreachEmail(
    CrmEmailRepository emails,
    CrmRepository crm,
    PartnerRepository partners,
    VolunteerRepository volunteers,
    OutboxRepository outbox,
    IEmailSender sender,
    IOptions<EmailOptions> options,
    ILogger<OutreachEmail> logger)
{
    /// <summary>
    /// How much of a conversation's id goes in its reply address: too much to
    /// guess, and short enough to look like an address.
    /// </summary>
    private const int TokenLength = 12;

    private readonly EmailOptions _options = options.Value;

    /// <summary>The address outreach goes out from.</summary>
    public string Mailbox => _options.OutreachAddress ?? _options.FromAddress;

    /// <summary>
    /// Where answers go when they do not come back here: a mailbox a person
    /// reads. Null once the site receives mail itself.
    /// </summary>
    public string? AnswersGoTo => _options.ReceivesMail ? null : _options.ReplyToAddress ?? Mailbox;

    /// <summary>Whose name a message goes out under: "Maya Okafor at PhillyPause".</summary>
    public async Task<string> SenderNameAsync(Guid? sentBy, CancellationToken ct = default) =>
        sentBy is Guid id && await volunteers.GetByIdAsync(id, ct) is { DisplayName: { Length: > 0 } name }
            ? $"{PersonName.Proper(name)} at {Organisation.Name}"
            : Organisation.Name;

    /// <summary>
    /// Sends and records. A reply continues the thread it answers; anything
    /// else starts one. Refused, with nothing sent, when it is to someone we
    /// do not contact or the ask's rules say no.
    /// </summary>
    public async Task<OutreachResult> SendAsync(OutreachLetter letter, CancellationToken ct = default)
    {
        var to = letter.To.Trim();
        var organization = letter.OrganizationId is Guid org ? await crm.GetOrganizationAsync(org, ct) : null;
        if (NeverContact.MatchesAddress(to) || NeverContact.Matches(organization?.Name, organization?.Website))
            return new OutreachResult.Refused("PhillyPause does not contact this organisation.");

        var ask = letter.EngagementId is Guid engagement ? await partners.GetAskAsync(engagement, ct) : null;
        var step = ask is null ? PartnerStep.Note : PartnerRules.StepForWriting(ask.Status);
        if (ask is not null && PartnerRules.Apply(ask.Status, ask.FollowedUpOn is not null, step) is AskMove.Refused no)
        {
            // The form this came from may just have gone twice, in which case the first one moved the ask.
            return await FindSentAsync(letter.SendId, ct) is { } already
                ? new OutreachResult.Sent(already)
                : new OutreachResult.Refused(no.Why);
        }

        var conversation = letter.ConversationId ?? Guid.NewGuid();
        var inReplyTo = letter.ConversationId is Guid existing
            ? await emails.GetLastMessageIdAsync(existing, ct)
            : null;

        // Our own Message-ID, sent with the mail, so a reply's In-Reply-To
        // points at a row we can find.
        var messageId = MessageIdFor(letter.SendId ?? Guid.NewGuid());

        var record = new CrmEmail(
            Id: Guid.Empty, EmailDirection.Outbound, letter.OrganizationId, letter.ContactId, letter.EngagementId,
            FromAddress: Mailbox, ToAddress: to, letter.Subject, letter.Body, messageId, inReplyTo,
            conversation, EmailStatus.Queued, ProviderMessageId: null, Error: null, letter.SentBy,
            OccurredAt: DateTimeOffset.UtcNow, CreatedAt: DateTimeOffset.UtcNow, NeedsTriage: false);

        // Recorded first: if the send throws, the attempt is still on the thread.
        var recorded = await emails.RecordAsync(record, ct);
        if (!recorded.IsNew && await emails.GetAsync(recorded.Id, ct) is { } first) return new OutreachResult.Sent(first);

        var result = await sender.SendAsync(
            new OutgoingEmail(to, letter.Subject, letter.Body, ReplyTo: AnswersGoTo ?? ReplyAddress(Mailbox, conversation),
                MessageId: messageId, InReplyTo: inReplyTo, From: Mailbox, FromName: await SenderNameAsync(letter.SentBy, ct)),
            ct);

        var status = result.Delivered
            ? (sender.IsLive ? EmailStatus.Sent : EmailStatus.Simulated)
            : EmailStatus.Failed;

        await emails.UpdateDeliveryAsync(recorded.Id, status, result.ProviderMessageId, result.Error, ct);

        if (status == EmailStatus.Failed)
            logger.LogError("Outreach email failed: {Error}", result.Error);
        // On the organization's timeline too: "what have we said to this
        // office" must not need two places to look.
        else if (ask is not null)
            await partners.RecordAsync(ask.OrganizationId, new PartnerEntry(step, ask.Id, null, InteractionKind.Email,
                $"“{letter.Subject}”, to {to}", record.OccurredAt, letter.ContactId), letter.SentBy, ct);
        else if (letter.OrganizationId is not null || letter.ContactId is not null)
            await crm.LogInteractionAsync(letter.OrganizationId, letter.ContactId, letter.EngagementId, InteractionKind.Email,
                record.OccurredAt, $"Sent: {letter.Subject}", letter.SentBy, ct);

        return new OutreachResult.Sent(record with { Id = recorded.Id, Status = status, ProviderMessageId = result.ProviderMessageId });
    }

    /// <summary>The message a form has already sent, or null when it has sent none.</summary>
    public async Task<CrmEmail?> FindSentAsync(Guid? sendId, CancellationToken ct = default) =>
        sendId is Guid id ? await emails.GetByMessageIdAsync(MessageIdFor(id), ct) : null;

    /// <summary>
    /// Takes in a message: threads it, says who it is from when we know them,
    /// and flags it for a person when we do not. Mail from a stranger is kept,
    /// not dropped. An answer to a partner's ask moves the ask, and whoever
    /// wrote to them is told.
    /// </summary>
    public async Task<CrmEmail?> ReceiveAsync(InboundEmail message, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message.From)) return null;

        // Mail that fails its own domain's checks is not taken at its word
        // about who sent it. The address it came to still counts: only
        // someone who has our message has that.
        var address = SenderAddress(message.From);
        var known = message.FailsChecks ? null : address;

        var thread = await FindThreadAsync(message, known, ct);
        var match = known is null ? null : await emails.FindContactByEmailAsync(known, ct);
        var organizationId = thread?.OrganizationId ?? match?.OrganizationId;

        var record = new CrmEmail(
            Id: Guid.Empty, EmailDirection.Inbound, organizationId, match?.ContactId, thread?.EngagementId,
            FromAddress: Clean(message.From), ToAddress: Clean(OurAddress(message.Recipients)),
            Subject: string.IsNullOrWhiteSpace(message.Subject) ? "(no subject)" : Clean(message.Subject),
            BodyText: Clean(message.TextBody),
            MessageId: string.IsNullOrWhiteSpace(message.MessageId) ? null : Clean(message.MessageId),
            InReplyTo: string.IsNullOrWhiteSpace(message.InReplyTo) ? null : Clean(message.InReplyTo),
            thread?.ConversationId ?? Guid.NewGuid(), EmailStatus.Sent, message.ProviderId, Error: null, SentBy: null,
            OccurredAt: message.ReceivedAt ?? DateTimeOffset.UtcNow, CreatedAt: DateTimeOffset.UtcNow,
            // Someone new, in no conversation of ours, waits for a person to say who they are.
            NeedsTriage: match is null && organizationId is null);

        var recorded = await emails.RecordAsync(record, ct);
        record = record with { Id = recorded.Id };

        // The same message handed over twice has already done all of this.
        if (!recorded.IsNew) return await emails.GetAsync(recorded.Id, ct) ?? record;

        var askId = message.IsAutomatic || organizationId is null
            ? null
            : await MoveAskAsync(organizationId.Value, record, address, ct);

        if (askId is null && (organizationId is not null || match is not null))
            await crm.LogInteractionAsync(organizationId, match?.ContactId, thread?.EngagementId, InteractionKind.Email,
                record.OccurredAt, message.IsAutomatic ? $"Automatic reply: {record.Subject}" : $"Received: {record.Subject}", null, ct);

        if (!message.IsAutomatic && organizationId is not null)
            await outbox.QueueAsync(OutboxKinds.OutreachNews, new { emailId = record.Id }, ct);

        return record;
    }

    /// <summary>
    /// A message the provider could not deliver. The thread and the timeline
    /// say so, whoever sent it is told, and an ask that never reached them goes
    /// back to To ask.
    /// </summary>
    public async Task UndeliveredAsync(string providerId, string why, CancellationToken ct = default)
    {
        if (await emails.MarkUndeliveredAsync(providerId, why, ct) is not { } lost) return;

        if (lost.OrganizationId is not null || lost.ContactId is not null)
            await crm.LogInteractionAsync(lost.OrganizationId, lost.ContactId, lost.EngagementId, InteractionKind.Note,
                DateTimeOffset.UtcNow, $"Not delivered: “{lost.Subject}”, to {lost.ToAddress}. Check the address.", null, ct);

        if (lost.EngagementId is Guid id && await partners.GetAskAsync(id, ct) is { Status: EngagementStatus.Outreach, FollowedUpOn: null } ask)
            await partners.CorrectAskAsync(ask.OrganizationId, ask.Id, EngagementStatus.Draft, ct);

        await outbox.QueueAsync(OutboxKinds.OutreachNews, new { emailId = lost.Id }, ct);
    }

    /// <summary>Strips a display name: "Jamie Lee &lt;jamie@x.test&gt;" becomes "jamie@x.test".</summary>
    public static string SenderAddress(string from)
    {
        var open = from.LastIndexOf('<');
        var close = from.LastIndexOf('>');
        return open >= 0 && close > open ? from[(open + 1)..close].Trim() : from.Trim();
    }

    /// <summary>
    /// "partners+3f9a1c77be02@…": an address of the conversation's own, so an
    /// answer finds its thread whoever at the partner sends it, and whatever
    /// their mail program does to the headers.
    /// </summary>
    internal static string ReplyAddress(string mailbox, Guid conversationId)
    {
        var at = mailbox.LastIndexOf('@');
        return at < 1 ? mailbox : $"{mailbox[..at]}+{conversationId.ToString("N")[..TokenLength]}{mailbox[at..]}";
    }

    /// <summary>The part of a conversation's id in an address of ours, or null.</summary>
    internal static string? TokenIn(string address, string mailbox)
    {
        var at = mailbox.LastIndexOf('@');
        var bare = SenderAddress(address).ToLowerInvariant();
        if (at < 1 || !bare.StartsWith($"{mailbox[..at]}+", StringComparison.OrdinalIgnoreCase)
                   || !bare.EndsWith(mailbox[at..], StringComparison.OrdinalIgnoreCase)) return null;

        var token = bare[(at + 1)..^(mailbox.Length - at)];
        return token.Length == TokenLength && token.All(char.IsAsciiHexDigit) ? token : null;
    }

    private async Task<EmailThreadContext?> FindThreadAsync(InboundEmail message, string? sender, CancellationToken ct)
    {
        foreach (var token in message.Recipients.Select(r => TokenIn(r, Mailbox)).OfType<string>())
        {
            if (await emails.FindThreadByTokenAsync(token, ct) is { } own) return own;
        }

        return await emails.FindThreadAsync(message.InReplyTo, sender, ct);
    }

    /// <summary>The ask an answer is about, moved; null when it is about none, or none we can tell.</summary>
    private async Task<Guid?> MoveAskAsync(Guid organizationId, CrmEmail email, string from, CancellationToken ct)
    {
        var ask = email.EngagementId is Guid id ? await partners.GetAskAsync(id, ct) : null;

        // They may write to us afresh rather than reply. With one thing asked
        // of them, that is what it is about; with several, a person can say.
        if (ask is null && email.EngagementId is null
            && (await partners.GetAsksAsync(organizationId, ct)).Where(a => a.IsOpen).ToList() is [var only]) ask = only;
        if (ask is null || ask.OrganizationId != organizationId) return null;

        var recorded = await partners.RecordAsync(organizationId, new PartnerEntry(
            PartnerRules.StepForHearing(ask.Status), ask.Id, null, InteractionKind.Email,
            $"“{email.Subject}”, from {from}", email.OccurredAt, email.ContactId), by: null, ct);

        return recorded is RecordResult.Recorded ? ask.Id : null;
    }

    private string MessageIdFor(Guid sendId) => $"<{sendId:N}@{DomainOf(Mailbox)}>";

    /// <summary>The address of ours it came to, for the thread to show.</summary>
    private string OurAddress(IReadOnlyList<string> recipients) =>
        recipients.FirstOrDefault(r => TokenIn(r, Mailbox) is not null) is not null
            ? Mailbox
            : recipients.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r)) ?? Mailbox;

    /// <summary>Postgres keeps any text but one with a null character in it.</summary>
    private static string Clean(string? text) => (text ?? string.Empty).Replace("\0", string.Empty).Trim();

    private static string DomainOf(string address)
    {
        var at = address.LastIndexOf('@');
        return at >= 0 && at < address.Length - 1 ? address[(at + 1)..].Trim('>', ' ') : "localhost";
    }
}
