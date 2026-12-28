using Dapper;
using ManyHands.Core;
using Npgsql;

namespace ManyHands.Data;

public sealed record ContactMatch(Guid ContactId, Guid? OrganizationId);

/// <summary>A conversation, and what it is about, which its later messages inherit.</summary>
public sealed record EmailThreadContext(Guid ConversationId, Guid? OrganizationId, Guid? EngagementId);

/// <summary>Where a message was recorded. <paramref name="IsNew"/> is false for one we already had.</summary>
public sealed record RecordedEmail(Guid Id, bool IsNew);

/// <summary>What happened to a message, for the email that tells whoever is dealing with them.</summary>
public sealed record OutreachNews(CrmEmail Email, string? OrganizationName, Guid? TellId);

/// <summary>
/// Outreach correspondence, shared by the team. Distinct from
/// EmailMessageRepository, which holds volunteers' own transactional mail and
/// is shown on no page.
/// </summary>
public sealed class CrmEmailRepository(NpgsqlDataSource db)
{
    private const string Columns =
        """
        id, direction, organization_id, contact_id, engagement_id, from_address, to_address,
        subject, body_text, message_id, in_reply_to, conversation_id, status, provider_message_id,
        error, sent_by, occurred_at, created_at, needs_triage
        """;

    public async Task<RecordedEmail> RecordAsync(CrmEmail email, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<RecordedEmail>(new CommandDefinition(
            """
            INSERT INTO crm_emails
              (direction, organization_id, contact_id, engagement_id, from_address, to_address,
               subject, body_text, message_id, in_reply_to, conversation_id, status,
               provider_message_id, error, sent_by, occurred_at, needs_triage)
            VALUES
              (@Direction, @OrganizationId, @ContactId, @EngagementId, @FromAddress, @ToAddress,
               @Subject, @BodyText, @MessageId, @InReplyTo, @ConversationId, @Status,
               @ProviderMessageId, @Error, @SentBy, @OccurredAt, @NeedsTriage)
            -- A provider can deliver the same inbound message twice, and a form
            -- can be sent twice; the unique index on message_id makes the
            -- second a no-op, not a duplicate. xmax is 0 on a fresh row alone.
            ON CONFLICT (message_id) WHERE message_id IS NOT NULL
            DO UPDATE SET message_id = EXCLUDED.message_id
            RETURNING id, (xmax = 0) AS is_new
            """,
            new
            {
                Direction = (int)email.Direction,
                email.OrganizationId,
                email.ContactId,
                email.EngagementId,
                email.FromAddress,
                email.ToAddress,
                email.Subject,
                email.BodyText,
                email.MessageId,
                email.InReplyTo,
                email.ConversationId,
                Status = (int)email.Status,
                email.ProviderMessageId,
                email.Error,
                email.SentBy,
                OccurredAt = email.OccurredAt.ToUniversalTime(),
                email.NeedsTriage
            },
            cancellationToken: ct));
    }

    public async Task UpdateDeliveryAsync(
        Guid id, EmailStatus status, string? providerMessageId, string? error, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE crm_emails SET status = @status, provider_message_id = @providerMessageId, error = @error WHERE id = @id",
            new { id, status = (int)status, providerMessageId, error }, cancellationToken: ct));
    }

    public Task<CrmEmail?> GetAsync(Guid id, CancellationToken ct = default) => GetOneAsync("id = @id", new { id }, ct);

    public Task<CrmEmail?> GetByMessageIdAsync(string messageId, CancellationToken ct = default) =>
        GetOneAsync("message_id = @messageId", new { messageId }, ct);

    private async Task<CrmEmail?> GetOneAsync(string where, object parameters, CancellationToken ct)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<CrmEmail>(new CommandDefinition(
            $"SELECT {Columns} FROM crm_emails WHERE {where}", parameters, cancellationToken: ct));
    }

    /// <summary>Which of the provider's ids are messages we already hold.</summary>
    public async Task<IReadOnlySet<string>> GetHeldAsync(IReadOnlyCollection<string> providerIds, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<string>(new CommandDefinition(
            "SELECT provider_message_id FROM crm_emails WHERE direction = 1 AND provider_message_id = ANY(@ids)",
            new { ids = providerIds.ToArray() }, cancellationToken: ct))).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The provider's ids of what we sent lately and have no bad news about.</summary>
    public async Task<IReadOnlySet<string>> GetAwaitingDeliveryAsync(TimeSpan within, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return (await conn.QueryAsync<string>(new CommandDefinition(
            """
            SELECT provider_message_id FROM crm_emails
            WHERE direction = 0 AND status = @sent AND provider_message_id IS NOT NULL
              AND occurred_at > now() - @within
            """,
            new { sent = (int)EmailStatus.Sent, within }, cancellationToken: ct))).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Marks a sent message as never having arrived. Null when it is not ours, or already marked.</summary>
    public async Task<CrmEmail?> MarkUndeliveredAsync(string providerId, string error, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<CrmEmail>(new CommandDefinition(
            $"""
             UPDATE crm_emails SET status = @failed, error = @error
             WHERE direction = 0 AND status = @sent AND provider_message_id = @providerId
             RETURNING {Columns}
             """,
            new { providerId, error, failed = (int)EmailStatus.Failed, sent = (int)EmailStatus.Sent }, cancellationToken: ct));
    }

    /// <summary>
    /// A message, and who should hear about it: whoever last wrote in the
    /// conversation, or else whoever looks after the partner. It has to be an
    /// organizer still: the message is a partner's, to the team.
    /// </summary>
    public async Task<OutreachNews?> GetNewsAsync(Guid id, CancellationToken ct = default)
    {
        if (await GetAsync(id, ct) is not { } email) return null;

        await using var conn = await db.OpenConnectionAsync(ct);
        var about = await conn.QuerySingleAsync<NewsRow>(new CommandDefinition(
            """
            SELECT (SELECT name FROM crm_organizations WHERE id = @OrganizationId) AS organization_name,
                   COALESCE(
                       (SELECT e.sent_by FROM crm_emails e
                         JOIN volunteers v ON v.id = e.sent_by
                         WHERE e.conversation_id = @ConversationId AND e.direction = 0 AND v.role >= @organizer AND NOT v.is_deleted
                         ORDER BY e.occurred_at DESC LIMIT 1),
                       (SELECT o.owner_id FROM crm_organizations o
                         JOIN volunteers v ON v.id = o.owner_id
                         WHERE o.id = @OrganizationId AND v.role >= @organizer AND NOT v.is_deleted)) AS tell_id
            """,
            new { email.OrganizationId, email.ConversationId, organizer = (int)VolunteerRole.Organizer }, cancellationToken: ct));
        return new(email, about.OrganizationName, about.TellId);
    }

    private sealed record NewsRow(string? OrganizationName, Guid? TellId);

    /// <summary>One row per conversation: the latest message, and whether anything in it still needs a person.</summary>
    public async Task<IReadOnlyList<EmailThreadSummary>> GetThreadsAsync(
        bool triageOnly = false, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<EmailThreadSummary>(new CommandDefinition(
            """
            SELECT * FROM (
              SELECT DISTINCT ON (e.conversation_id)
                     e.conversation_id, e.subject, e.from_address, e.to_address,
                     e.occurred_at AS last_message_at, e.direction,
                     o.name      AS organization_name,
                     c.full_name AS contact_name,
                     (SELECT count(*)::int FROM crm_emails m WHERE m.conversation_id = e.conversation_id) AS message_count,
                     (SELECT bool_or(m.needs_triage) FROM crm_emails m WHERE m.conversation_id = e.conversation_id) AS needs_triage
              FROM crm_emails e
              LEFT JOIN crm_organizations o ON o.id = e.organization_id
              LEFT JOIN crm_contacts c      ON c.id = e.contact_id
              ORDER BY e.conversation_id, e.occurred_at DESC
            ) t
            WHERE NOT @triageOnly OR t.needs_triage
            ORDER BY t.last_message_at DESC
            LIMIT 300
            """,
            new { triageOnly }, cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<IReadOnlyList<CrmEmail>> GetThreadAsync(Guid conversationId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<CrmEmail>(new CommandDefinition(
            $"SELECT {Columns} FROM crm_emails WHERE conversation_id = @conversationId ORDER BY occurred_at",
            new { conversationId }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>Outreach mail about one organization, newest first.</summary>
    public async Task<IReadOnlyList<CrmEmail>> GetForOrganizationAsync(Guid organizationId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<CrmEmail>(new CommandDefinition(
            $"SELECT {Columns} FROM crm_emails WHERE organization_id = @organizationId ORDER BY occurred_at DESC LIMIT 50",
            new { organizationId }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// Which thread a reply belongs to. In-Reply-To first: it is the reliable
    /// signal when the provider kept our Message-ID. Failing that, the latest
    /// thread we wrote to this sender in, recently — far better than matching
    /// on subject lines, which would merge unrelated conversations.
    /// </summary>
    /// <param name="sender">Null when the message may not be from who it says.</param>
    public async Task<EmailThreadContext?> FindThreadAsync(string? inReplyTo, string? sender, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);

        if (!string.IsNullOrWhiteSpace(inReplyTo)
            && await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition(
                "SELECT conversation_id FROM crm_emails WHERE message_id = @inReplyTo LIMIT 1",
                new { inReplyTo = inReplyTo.Trim() }, cancellationToken: ct)) is Guid replied)
        {
            return await GetContextAsync(conn, replied, ct);
        }

        if (sender is null) return null;

        return await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition(
            """
            SELECT conversation_id FROM crm_emails
            WHERE direction = 0 AND lower(to_address) = lower(@sender)
              AND occurred_at > now() - interval '90 days'
            ORDER BY occurred_at DESC
            LIMIT 1
            """,
            new { sender }, cancellationToken: ct)) is Guid latest
            ? await GetContextAsync(conn, latest, ct)
            : null;
    }

    /// <summary>The conversation whose own reply address carries <paramref name="token"/>, the start of its id.</summary>
    public async Task<EmailThreadContext?> FindThreadByTokenAsync(string token, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<Guid?>(new CommandDefinition(
            """
            SELECT conversation_id FROM crm_emails
            WHERE direction = 0 AND starts_with(replace(conversation_id::text, '-', ''), lower(@token))
            ORDER BY occurred_at DESC
            LIMIT 1
            """,
            new { token }, cancellationToken: ct)) is Guid id
            ? await GetContextAsync(conn, id, ct)
            : null;
    }

    /// <summary>What a conversation is about: the last thing any of its messages was filed under.</summary>
    private static Task<EmailThreadContext> GetContextAsync(NpgsqlConnection conn, Guid conversationId, CancellationToken ct) =>
        conn.QuerySingleAsync<EmailThreadContext>(new CommandDefinition(
            """
            SELECT @conversationId AS conversation_id,
                   (SELECT organization_id FROM crm_emails
                     WHERE conversation_id = @conversationId AND organization_id IS NOT NULL
                     ORDER BY occurred_at DESC LIMIT 1) AS organization_id,
                   (SELECT engagement_id FROM crm_emails
                     WHERE conversation_id = @conversationId AND engagement_id IS NOT NULL
                     ORDER BY occurred_at DESC LIMIT 1) AS engagement_id
            """,
            new { conversationId }, cancellationToken: ct));

    /// <summary>
    /// The Message-ID to answer in a thread, so ours threads in the
    /// recipient's mail client too: their latest, or our own when they have
    /// not written.
    /// </summary>
    public async Task<string?> GetLastMessageIdAsync(Guid conversationId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<string?>(new CommandDefinition(
            """
            SELECT message_id FROM crm_emails
            WHERE conversation_id = @conversationId AND message_id IS NOT NULL
            ORDER BY direction DESC, occurred_at DESC LIMIT 1
            """,
            new { conversationId }, cancellationToken: ct));
    }

    /// <summary>Says who an untriaged thread is with, and clears it from the triage queue.</summary>
    public async Task<bool> TriageAsync(
        Guid conversationId, Guid? contactId, Guid? organizationId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE crm_emails
            SET contact_id      = COALESCE(@contactId, contact_id),
                organization_id = COALESCE(@organizationId, organization_id),
                needs_triage    = false
            WHERE conversation_id = @conversationId
            """,
            new { conversationId, contactId, organizationId }, cancellationToken: ct)) > 0;
    }

    /// <summary>Matches a sender to someone we already know.</summary>
    public async Task<ContactMatch?> FindContactByEmailAsync(string email, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<ContactMatch>(new CommandDefinition(
            """
            SELECT id AS contact_id, organization_id FROM crm_contacts
            WHERE lower(email) = lower(@email) AND NOT is_deleted
            ORDER BY created_at
            LIMIT 1
            """,
            new { email }, cancellationToken: ct));
    }

    // --- templates ---------------------------------------------------------

    public async Task<IReadOnlyList<CrmEmailTemplate>> GetTemplatesAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<CrmEmailTemplate>(new CommandDefinition(
            "SELECT id, name, subject, body_text, created_at FROM crm_email_templates WHERE NOT is_deleted ORDER BY name",
            cancellationToken: ct));
        return rows.AsList();
    }

    public async Task<Guid> AddTemplateAsync(string name, string subject, string bodyText, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.ExecuteScalarAsync<Guid>(new CommandDefinition(
            "INSERT INTO crm_email_templates (name, subject, body_text) VALUES (@name, @subject, @bodyText) RETURNING id",
            new { name, subject, bodyText }, cancellationToken: ct));
    }

    public async Task<bool> DeleteTemplateAsync(Guid id, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(
            "UPDATE crm_email_templates SET is_deleted = true, deleted_at = now() WHERE id = @id AND NOT is_deleted",
            new { id }, cancellationToken: ct)) > 0;
    }
}
