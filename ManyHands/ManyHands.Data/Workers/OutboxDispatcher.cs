using System.Globalization;
using System.Text.Json;
using ManyHands.Core;
using ManyHands.Data.Discord;
using ManyHands.Data.Email;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ManyHands.Data.Workers;

/// <summary>
/// Turns outbox rows into messages volunteers actually receive.
///
/// The outbox is at-least-once, so every handler survives running twice. Where
/// a natural key exists it is used, and a redelivery finds the work done.
/// Where none exists — a Resend send offers no idempotency key — a crash
/// between sending and marking the row processed really does send a second
/// copy. Stated plainly rather than implied to be handled.
/// </summary>
public sealed class OutboxDispatcher(
    NotificationQueries notifications,
    VolunteerRepository volunteers,
    ActivityRepository activities,
    ActivityAdminRepository activityAdmin,
    ReportingRepository reporting,
    PingRepository pings,
    InviteRepository invites,
    AuthTokenRepository tokens,
    CrmEmailRepository outreach,
    PartnerRepository partners,
    EmailDispatcher email,
    DiscordQueries discordQueries,
    IDiscordSender discord,
    IOptions<DiscordOptions> discordOptions,
    ILogger<OutboxDispatcher> logger)
{
    private readonly DiscordOptions _discord = discordOptions.Value;

    private string BaseUrl => email.PublicBaseUrl;

    public async Task DispatchAsync(OutboxMessage message, CancellationToken ct)
    {
        switch (message.Kind)
        {
            case OutboxKinds.SignupConfirmed:
                await HandleSignupConfirmedAsync(message, ct);
                break;

            case OutboxKinds.SignupPromoted:
                await HandlePromotedAsync(message, ct);
                break;

            case OutboxKinds.ActivityReminder:
                await HandleReminderAsync(message, ct);
                break;

            case OutboxKinds.MemberWelcome:
                await HandleWelcomeAsync(message, ct);
                break;

            case OutboxKinds.MemberConfirm:
                await HandleConfirmAsync(message, nudge: false, ct);
                break;

            case OutboxKinds.MemberNudge:
                await HandleConfirmAsync(message, nudge: true, ct);
                break;

            case OutboxKinds.ActivityPublished:
                await HandlePublishedAsync(message, ct);
                break;

            case OutboxKinds.InviteSent:
                await HandleInviteAsync(message, ct);
                break;

            case OutboxKinds.OutreachNews:
                await HandleOutreachNewsAsync(message, ct);
                break;

            case OutboxKinds.PartnersMonday:
                await HandlePartnersMondayAsync(message, ct);
                break;

            default:
                // Marked processed by the worker: an unknown kind will not
                // become known by retrying it.
                logger.LogWarning("Unknown outbox kind {Kind} (id {Id})", message.Kind, message.Id);
                break;
        }
    }

    private async Task HandleSignupConfirmedAsync(OutboxMessage message, CancellationToken ct)
    {
        if (ReadGuid(message.Payload, "signupId") is not Guid signupId) return;

        var n = await notifications.GetSignupAsync(signupId, ct);
        if (n is null) return;

        var confirmUrl = await volunteers.GetByIdAsync(n.VolunteerId, ct) is { EmailVerifiedAt: null, CanReceiveEmail: true }
            ? email.Link(ManyHandsPaths.ConfirmJoin(await tokens.IssueConfirmationAsync(n.VolunteerId, ct)))
            : null;

        var content = EmailTemplates.SignupConfirmation(
            email.Site, n.DisplayName, About(n), waitlisted: n.Status == SignupStatus.Waitlisted,
            email.UnsubscribeUrl(n.CommsKey), confirmUrl);

        await email.SendAsync(n.AsVolunteer(), content, "signup.confirmation", ct: ct);

        // Nothing past the email may fail this row: the retry would send the
        // email again. Both Discord steps are best effort.
        if (n.DiscordUserId is ulong discordUserId && !n.IsDeleted)
        {
            // A nudge beside the email, not instead of it. No idempotency key
            // exists for a DM, so a redelivery repeats it, as it does the email.
            await TryDiscordAsync(() => discord.SendDirectMessageAsync(
                discordUserId, DiscordMessages.SignupConfirmation(n, BaseUrl), ct), "signup DM", n.SignupId);
        }

        await NoteSignupInThreadAsync(n, ct);
    }

    /// <summary>
    /// Keeps the activity's thread visibly filling up. Claimed like a ping, so
    /// a redelivered row does not post the note twice.
    /// </summary>
    private async Task NoteSignupInThreadAsync(SignupNotification n, CancellationToken ct)
    {
        await TryDiscordAsync(async () =>
        {
            if (await discordQueries.GetAnnouncementThreadAsync(n.ActivityId, ct) is not ulong thread) return true;
            if (!await pings.TryClaimAsync(n.ActivityId, n.VolunteerId, PingChannel.Thread, ct)) return true;

            var delivered = await discord.PostToThreadAsync(thread, DiscordMessages.ThreadSignupNote(n.Status), ct);
            await pings.MarkDeliveredAsync(n.ActivityId, n.VolunteerId, PingChannel.Thread, delivered, ct);
            return delivered;
        }, "thread note", n.SignupId);
    }

    private async Task TryDiscordAsync(Func<Task<bool>> send, string what, Guid signupId)
    {
        try
        {
            if (!await send())
                logger.LogInformation("Discord {What} for signup {SignupId} not delivered; the email was sent", what, signupId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Discord {What} for signup {SignupId} failed; the email was sent", what, signupId);
        }
    }

    /// <summary>
    /// The waitlist kept its promise: a cancellation freed a place and this
    /// signup now holds it. A redelivery re-sends the good news, which beats
    /// never sending it.
    /// </summary>
    private async Task HandlePromotedAsync(OutboxMessage message, CancellationToken ct)
    {
        if (ReadGuid(message.Payload, "signupId") is not Guid signupId) return;

        var n = await notifications.GetSignupAsync(signupId, ct);

        // Cancelled or gone between queue and dispatch: say nothing.
        if (n is null || n.Status != SignupStatus.Confirmed) return;

        var content = EmailTemplates.WaitlistPromoted(
            email.Site, n.DisplayName, About(n), email.UnsubscribeUrl(n.CommsKey));

        await email.SendAsync(n.AsVolunteer(), content, "signup.promoted", ct: ct);
    }

    private async Task HandleReminderAsync(OutboxMessage message, CancellationToken ct)
    {
        if (ReadGuid(message.Payload, "signupId") is not Guid signupId) return;

        var n = await notifications.GetSignupAsync(signupId, ct);

        // Cancelled after the reminder was queued, or the time was cleared: do not nag.
        if (n?.StartsAt is null || n.Status != SignupStatus.Confirmed) return;

        var content = EmailTemplates.ActivityReminder(
            email.Site, n.DisplayName, About(n), email.UnsubscribeUrl(n.CommsKey));

        await email.SendAsync(n.AsVolunteer(), content, "activity.reminder", ct: ct);
    }

    /// <summary>The activity a signup's email is about, with its picture if it has one.</summary>
    private EmailActivity About(SignupNotification n) =>
        new(n.Title, n.Slug, n.StartsAt, n.Location, n.MeetingUrl, email.FeatureOf(n.Slug));

    private async Task HandleWelcomeAsync(OutboxMessage message, CancellationToken ct)
    {
        if (ReadGuid(message.Payload, "volunteerId") is not Guid volunteerId) return;

        var volunteer = await volunteers.GetByIdAsync(volunteerId, ct);
        if (volunteer is null) return;

        var content = EmailTemplates.Welcome(email.Site, volunteer.DisplayName, email.UnsubscribeUrl(volunteer.CommsKey));

        await email.SendAsync(volunteer, content, "member.welcome", ct: ct);
    }

    /// <summary>
    /// The joining email, or its one reminder. The link is minted here, so it
    /// exists only in the email. Someone who confirmed, removed themselves or
    /// unsubscribed in the meantime gets nothing: the reminder waits three
    /// days, and most people will have answered by then.
    /// </summary>
    private async Task HandleConfirmAsync(OutboxMessage message, bool nudge, CancellationToken ct)
    {
        if (ReadGuid(message.Payload, "volunteerId") is not Guid volunteerId) return;

        var volunteer = await volunteers.GetByIdAsync(volunteerId, ct);
        if (volunteer is null || volunteer.EmailVerifiedAt is not null || !volunteer.CanReceiveEmail) return;

        var confirmUrl = email.Link(ManyHandsPaths.ConfirmJoin(await tokens.IssueConfirmationAsync(volunteerId, ct)));
        var removeUrl = email.Link(ManyHandsPaths.Remove(volunteer.CommsKey));

        var content = nudge
            ? EmailTemplates.ConfirmNudge(email.Site, volunteer.DisplayName, confirmUrl, removeUrl)
            : EmailTemplates.ConfirmJoin(email.Site, volunteer.DisplayName, confirmUrl, removeUrl, AuthTokenRepository.ConfirmationLifetime);

        await email.SendAsync(volunteer, content, nudge ? OutboxKinds.MemberNudge : OutboxKinds.MemberConfirm, ct: ct);
    }

    /// <summary>
    /// Announces the activity on Discord, then tells the people whose interests
    /// match: by DM if they linked Discord, by email if not, never both. Each
    /// person carries their own claim, so a redelivered row resumes where it
    /// stopped rather than reaching anyone twice, and an activity with no types
    /// pings nobody: there is no interest to match.
    /// </summary>
    private async Task HandlePublishedAsync(OutboxMessage message, CancellationToken ct)
    {
        if (ReadGuid(message.Payload, "activityId") is not Guid activityId) return;

        // Unpublished or gone between queue and dispatch: announce nothing.
        var activity = await activities.GetPublishedByIdAsync(activityId, ct);
        var draft = await activityAdmin.GetAsync(activityId, ct);
        if (activity is null || draft is null) return;

        await AnnounceAsync(activity, ct);

        // Reached whether or not this delivery is the one that announced: a row
        // redelivered after the pings half-finished must pick up the rest.
        var audience = await reporting.GetInterestedAsync(draft.TypeIds, ct);
        var dm = DiscordMessages.InterestPing(activity, BaseUrl);
        int dms = 0, emails = 0;

        foreach (var volunteer in audience.Where(v => v.MayContact))
        {
            if (volunteer.DiscordUserId is ulong discordUserId)
            {
                if (!await pings.TryClaimAsync(activityId, volunteer.Id, PingChannel.DirectMessage, ct)) continue;

                bool delivered;
                try
                {
                    delivered = await discord.SendDirectMessageAsync(discordUserId, dm, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One person's DM must not abort everyone else's.
                    logger.LogWarning(ex, "Interest DM to volunteer {VolunteerId} threw", volunteer.Id);
                    delivered = false;
                }

                await pings.MarkDeliveredAsync(activityId, volunteer.Id, PingChannel.DirectMessage, delivered, ct);
                if (delivered) dms++;

                // Discord throttles a burst of DMs hard and silently.
                if (_discord.SendDelay > TimeSpan.Zero && discord.IsLive) await Task.Delay(_discord.SendDelay, ct);
                continue;
            }

            // Not until the address is known to be theirs: what joining from
            // the site asks of them first.
            if (!volunteer.CanReceiveEmail || volunteer.EmailVerifiedAt is null) continue;
            if (!await pings.TryClaimAsync(activityId, volunteer.Id, PingChannel.Email, ct)) continue;

            var content = EmailTemplates.InterestPing(
                email.Site, volunteer.DisplayName,
                new(activity.Title, activity.Slug, activity.StartsAt, activity.Location, Feature: email.FeatureOf(activity.Slug)),
                email.UnsubscribeUrl(volunteer.CommsKey));

            var status = await email.SendAsync(volunteer, content, "interest.ping", ct: ct);
            var sent = status is EmailStatus.Sent or EmailStatus.Simulated;
            await pings.MarkDeliveredAsync(activityId, volunteer.Id, PingChannel.Email, sent, ct);
            if (sent) emails++;
        }

        logger.LogInformation(
            "Interest pings for activity {ActivityId}: {Dms} by Discord, {Emails} by email, of {Audience} interested",
            activityId, dms, emails, audience.Count);
    }

    /// <summary>
    /// The Discord post and its thread, once per activity. Discord offers no
    /// idempotency key, so the claim in <c>external_publications</c> is the
    /// guard. An undelivered post throws, leaving the claim open for the
    /// outbox to retry; the pings that follow carry their own claims.
    /// </summary>
    private async Task AnnounceAsync(ActivityListItem activity, CancellationToken ct)
    {
        if (!await discordQueries.TryClaimAnnouncementAsync(activity.Id, ct)) return;

        var posted = await discord.AnnounceWithThreadAsync(
            DiscordMessages.Announcement(activity, BaseUrl), DiscordMessages.ThreadName(activity), ct);

        if (!posted.Delivered)
        {
            var error = $"The Discord announcement for activity {activity.Id} was not delivered.";
            await discordQueries.MarkAnnouncementFailedAsync(activity.Id, error, ct);
            throw new InvalidOperationException(error);
        }

        // Closed whether it reached Discord or only the log, so a token added
        // later does not announce months-old work.
        await discordQueries.MarkAnnouncedAsync(activity.Id, posted.MessageId, posted.ThreadId,
            _discord.GuildId is ulong guild ? DiscordMessages.MessageUrl(guild, posted.ChannelId, posted.MessageId) : null, ct);
    }

    /// <summary>
    /// Mints the invite link and mails it. Minted here rather than when the
    /// organizer pressed Invite, so it exists only in the email.
    /// </summary>
    private async Task HandleInviteAsync(OutboxMessage message, CancellationToken ct)
    {
        if (ReadGuid(message.Payload, "inviteId") is not Guid inviteId) return;

        // Revoked, accepted or expired since: all normal, and nothing to send.
        if (await invites.IssueLinkAsync(inviteId, ct) is not { } issued) return;

        var content = EmailTemplates.Invite(
            email.Site, issued.Invite.InvitedByName, issued.Invite.Note,
            joinUrl: email.Link(ManyHandsPaths.AcceptInvite(issued.Token)),
            validFor: InviteRepository.Lifetime);

        // No volunteer yet, and so no unsubscribe: there is nothing to leave
        // until they accept. One unsolicited invite is what the organizer
        // vouched for by sending it.
        await email.SendRawAsync(null, issued.Invite.Email, content, "invite.sent", ct: ct);
    }

    /// <summary>
    /// Someone answered outreach mail, or a message of ours never reached them.
    /// Nobody sits watching the inbox, so whoever is dealing with them hears
    /// of it by email. With nobody dealing with them, it waits in the inbox.
    /// </summary>
    private async Task HandleOutreachNewsAsync(OutboxMessage message, CancellationToken ct)
    {
        if (ReadGuid(message.Payload, "emailId") is not Guid emailId) return;
        if (await outreach.GetNewsAsync(emailId, ct) is not { TellId: Guid tellId } news) return;
        if (await volunteers.GetByIdAsync(tellId, ct) is not { IsDeleted: false } writer) return;

        var content = news.Email.Direction == EmailDirection.Inbound
            ? EmailTemplates.OutreachAnswered(email.Site, writer.DisplayName, news, email.UnsubscribeUrl(writer.CommsKey))
            : EmailTemplates.OutreachUndelivered(email.Site, writer.DisplayName, news, email.UnsubscribeUrl(writer.CommsKey));

        await email.SendAsync(writer, content, OutboxKinds.OutreachNews, ct: ct);
    }

    /// <summary>
    /// One organizer's partners for the week, worked out as it is sent. Nothing
    /// goes to someone who is no longer an organizer, when there is nothing to
    /// say, or once the day has passed: Tuesday is too late for Monday's list.
    /// </summary>
    private async Task HandlePartnersMondayAsync(OutboxMessage message, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var today = LocalTime.Day(now);

        if (ReadGuid(message.Payload, "volunteerId") is not Guid volunteerId) return;
        if (!DateOnly.TryParse(ReadString(message.Payload, "on"), CultureInfo.InvariantCulture, out var on) || on != today) return;
        if (await volunteers.GetByIdAsync(volunteerId, ct) is not { IsDeleted: false } organizer
            || !organizer.IsAtLeast(VolunteerRole.Organizer)) return;

        var week = await partners.GetWeekAsync(volunteerId, email.LedWith, now, ct);
        if (week.IsEmpty) return;

        await email.SendAsync(organizer,
            EmailTemplates.PartnersMonday(email.Site, organizer.DisplayName, week, today, email.UnsubscribeUrl(organizer.CommsKey)),
            OutboxKinds.PartnersMonday, ct: ct);
    }

    internal static Guid? ReadGuid(string payload, string property) =>
        Guid.TryParse(ReadString(payload, property), out var id) ? id : null;

    private static string? ReadString(string payload, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(payload);
            return doc.RootElement.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
