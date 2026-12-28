using Dapper;
using ManyHands.Core;
using Npgsql;

namespace ManyHands.Data;

/// <summary>What an organizer sets on a partner.</summary>
public sealed record PartnerFields(
    string? Priority, PartnerStage Stage, Guid? OwnerId, Audience? Audience, string? Category,
    string? TrackingCode, string? ContactChannel, string? FoundVia, string? WhyTheyFit);

public enum PartnerSaveResult
{
    Saved,
    NotFound,
    /// <summary>Another live organization already has that tracking code.</summary>
    CodeTaken,
    /// <summary>PhillyPause does not contact this organisation (<see cref="NeverContact"/>).</summary>
    NeverContact
}

/// <summary>An ask that may not exist yet: what, and for which event, if any.</summary>
public sealed record NewAsk(AskRung Rung, Guid? ActivityId);

/// <summary>
/// Something that happened with a partner. It is about <paramref name="AskId"/>,
/// or about <paramref name="NewAsk"/>, made as it is recorded; a plain note
/// may be about neither.
/// </summary>
public sealed record PartnerEntry(
    PartnerStep Step, Guid? AskId, NewAsk? NewAsk, InteractionKind How, string? Note, DateTimeOffset At,
    Guid? ContactId = null);

public abstract record RecordResult
{
    private RecordResult() { }

    /// <summary><paramref name="BecameOwner"/>: nobody had them, so whoever recorded it now does.</summary>
    public sealed record Recorded(Guid? AskId, bool BecameOwner) : RecordResult;

    /// <summary><paramref name="Why"/> is for the organizer to read.</summary>
    public sealed record Refused(string Why) : RecordResult;

    public sealed record NotFound : RecordResult;
}

/// <summary>What an import did: what went in, what was refused, and why.</summary>
public sealed record PartnerImportReport(
    int Added,
    int Updated,
    int LinksAdded,
    int PeopleAdded,
    IReadOnlyList<string> Refused,
    IReadOnlyList<string> Problems);

/// <summary>
/// Partner outreach on top of the CRM: an organization is a partner once it
/// has a stage, and an engagement is an ask once it has a rung
/// (<see cref="PartnerAsk"/>). Signups are counted by tracking code, from
/// <c>volunteers.source</c>, including people who have since deleted
/// themselves: a partner who brought twelve still brought twelve.
/// </summary>
public sealed class PartnerRepository(NpgsqlDataSource db)
{
    // Dapper maps onto constructor parameters by name, never onto value tuples.
    private sealed record IdRow(Guid Id);
    private sealed record PartnerRow(string Name, string? Website, PartnerStage? Stage, Guid? OwnerId);
    private sealed record AskRow(EngagementStatus Status, bool FollowedUp);
    private sealed record CardRow(
        Guid OrganizationId, string Name, string? Priority, PartnerStage Stage, Guid? OwnerId, string? OwnerName,
        string? ContactChannel, int People, int SignedUp);

    private const string AskSelect =
        """
        SELECT e.id, e.organization_id, e.ask_rung, e.status, e.activity_id, a.title AS activity_title,
               (a.starts_at AT TIME ZONE @zone)::date      AS activity_on,
               (e.asked_at AT TIME ZONE @zone)::date       AS asked_on,
               (e.followed_up_at AT TIME ZONE @zone)::date AS followed_up_on,
               (e.replied_at AT TIME ZONE @zone)::date     AS replied_on,
               COALESCE(e.followed_up_at > e.replied_at, false) AS their_turn
        FROM crm_engagements e
        LEFT JOIN activities a ON a.id = e.activity_id
        WHERE e.ask_rung IS NOT NULL AND NOT e.is_deleted
        """;

    public async Task<IReadOnlyList<PartnerSummary>> GetPartnersAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<PartnerSummary>(new CommandDefinition(
            """
            SELECT o.id, o.name, o.priority, o.stage, o.owner_id, v.display_name AS owner_name,
                   o.audience, o.category, o.tracking_code, o.contact_channel,
                   (SELECT count(*)::int FROM crm_contacts c
                     WHERE c.organization_id = o.id AND NOT c.is_deleted)      AS people,
                   COALESCE(m.members, 0)   AS members,
                   COALESCE(m.confirmed, 0) AS confirmed_members,
                   (SELECT max(i.occurred_at) FROM crm_interactions i
                     WHERE i.organization_id = o.id)                           AS last_touch_at
            FROM crm_organizations o
            LEFT JOIN volunteers v ON v.id = o.owner_id
            LEFT JOIN LATERAL (
                SELECT count(*)::int AS members,
                       (count(*) FILTER (WHERE v.email_verified_at IS NOT NULL))::int AS confirmed
                FROM volunteers v
                WHERE v.source = o.tracking_code
            ) m ON o.tracking_code IS NOT NULL
            WHERE NOT o.is_deleted AND o.stage IS NOT NULL
            ORDER BY o.priority NULLS LAST, lower(o.name)
            """,
            cancellationToken: ct));

        var asks = (await conn.QueryAsync<PartnerAsk>(new CommandDefinition(
            AskSelect, new { zone = Organisation.TimeZone }, cancellationToken: ct))).ToLookup(a => a.OrganizationId);

        return [.. rows.Select(p => p with { Asks = [.. asks[p.Id]] })];
    }

    public async Task<PartnerDetails?> GetPartnerAsync(Guid organizationId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<PartnerDetails>(new CommandDefinition(
            """
            SELECT o.id, o.priority, o.stage, o.owner_id, v.display_name AS owner_name, o.audience, o.category,
                   o.tracking_code, o.contact_channel, o.found_via, o.why_they_fit
            FROM crm_organizations o
            LEFT JOIN volunteers v ON v.id = o.owner_id
            WHERE o.id = @organizationId AND NOT o.is_deleted
            """,
            new { organizationId }, cancellationToken: ct));
    }

    /// <summary>Makes an organization a partner, or changes one.</summary>
    public async Task<PartnerSaveResult> SavePartnerAsync(
        Guid organizationId, PartnerFields fields, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);

        var org = await GetRowAsync(conn, null, organizationId, ct);
        if (org is null) return PartnerSaveResult.NotFound;
        if (NeverContact.Matches(org.Name, org.Website)) return PartnerSaveResult.NeverContact;

        try
        {
            await conn.ExecuteAsync(new CommandDefinition(
                """
                UPDATE crm_organizations
                SET priority = @priority, stage = @stage, owner_id = @ownerId, audience = @audience,
                    category = @category, tracking_code = @code, contact_channel = @channel,
                    found_via = @foundVia, why_they_fit = @why
                WHERE id = @organizationId AND NOT is_deleted
                """,
                new
                {
                    organizationId,
                    priority = PartnerSheet.Priority(fields.Priority),
                    stage = (int)fields.Stage,
                    ownerId = fields.OwnerId,
                    audience = (int?)fields.Audience,
                    category = Blank(fields.Category),
                    code = TrackingCode.Normalize(fields.TrackingCode),
                    channel = Blank(fields.ContactChannel),
                    foundVia = Blank(fields.FoundVia),
                    why = Blank(fields.WhyTheyFit)
                }, cancellationToken: ct));
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return PartnerSaveResult.CodeTaken;
        }

        return PartnerSaveResult.Saved;
    }

    /// <summary>"I'll take it": gives a partner nobody has to whoever asked. Never takes one from someone else.</summary>
    public async Task<bool> TakeAsync(Guid organizationId, Guid volunteerId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE crm_organizations SET owner_id = @volunteerId
            WHERE id = @organizationId AND owner_id IS NULL AND stage IS NOT NULL AND NOT is_deleted
            """,
            new { organizationId, volunteerId }, cancellationToken: ct)) > 0;
    }

    // --- asks and the board --------------------------------------------------

    /// <summary>What partners can be asked to help with: published events still ahead, and any already asked about.</summary>
    public async Task<IReadOnlyList<PartnerEvent>> GetEventsAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<PartnerEvent>(new CommandDefinition(
            """
            SELECT a.id, a.title, a.slug, a.starts_at, a.location
            FROM activities a
            WHERE (a.is_published AND a.starts_at > now() - interval '1 day')
               OR EXISTS (SELECT 1 FROM crm_engagements e
                           WHERE e.activity_id = a.id AND e.ask_rung IS NOT NULL AND NOT e.is_deleted)
            ORDER BY a.starts_at NULLS LAST, a.title
            """,
            cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// The board for one event: every ask made for it, and every partner not
    /// asked yet unless they are being left be. With no event, only the asks
    /// that hang on none.
    /// </summary>
    public async Task<IReadOnlyList<PartnerCard>> GetBoardAsync(Guid? activityId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var cards = (await conn.QueryAsync<CardRow>(new CommandDefinition(
            """
            SELECT o.id AS organization_id, o.name, o.priority, o.stage, o.owner_id, v.display_name AS owner_name,
                   o.contact_channel,
                   (SELECT count(*)::int FROM crm_contacts c
                     WHERE c.organization_id = o.id AND NOT c.is_deleted)              AS people,
                   (SELECT count(*)::int FROM signups g
                     WHERE g.activity_id = @activityId AND g.referral = o.tracking_code
                       AND g.status <> @cancelled)                                     AS signed_up
            FROM crm_organizations o
            LEFT JOIN volunteers v ON v.id = o.owner_id
            WHERE NOT o.is_deleted AND o.stage IS NOT NULL
            ORDER BY o.priority NULLS LAST, lower(o.name)
            """,
            new { activityId, cancelled = (int)SignupStatus.Cancelled }, cancellationToken: ct))).AsList();

        var asks = (await conn.QueryAsync<PartnerAsk>(new CommandDefinition(
            AskSelect + " ORDER BY e.created_at",
            new { zone = Organisation.TimeZone }, cancellationToken: ct))).ToLookup(a => a.OrganizationId);

        return
        [
            .. cards.SelectMany(c =>
            {
                var card = new PartnerCard(c.OrganizationId, c.Name, c.Priority, c.Stage, c.OwnerId, c.OwnerName,
                    c.ContactChannel, c.People, c.SignedUp);
                var forThis = asks[c.OrganizationId].Where(a => a.ActivityId == activityId).ToList();
                if (forThis.Count > 0) return forThis.Select(a => card with { Ask = a });
                if (activityId is null || c.Stage == PartnerStage.NotNow) return [];
                return Enumerable.Repeat(card with { Elsewhere = asks[c.OrganizationId].FirstOrDefault(a => a.IsOpen) }, 1);
            })
        ];
    }

    /// <summary>Everything asked of one partner: open asks first, then the latest.</summary>
    public async Task<IReadOnlyList<PartnerAsk>> GetAsksAsync(Guid organizationId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<PartnerAsk>(new CommandDefinition(
            AskSelect + " AND e.organization_id = @organizationId ORDER BY e.created_at DESC",
            new { zone = Organisation.TimeZone, organizationId }, cancellationToken: ct));
        return [.. rows.OrderByDescending(a => a.IsOpen)];
    }

    /// <summary>One ask; null for a lobbying engagement or nothing at all.</summary>
    public async Task<PartnerAsk?> GetAskAsync(Guid engagementId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<PartnerAsk>(new CommandDefinition(
            AskSelect + " AND e.id = @engagementId AND e.organization_id IS NOT NULL",
            new { zone = Organisation.TimeZone, engagementId }, cancellationToken: ct));
    }

    /// <summary>The partner an ask belongs to; null for a lobbying engagement or nothing at all.</summary>
    public async Task<Guid?> GetPartnerOfAskAsync(Guid engagementId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return (await conn.QuerySingleOrDefaultAsync<IdRow>(new CommandDefinition(
            """
            SELECT organization_id AS id FROM crm_engagements
            WHERE id = @engagementId AND ask_rung IS NOT NULL AND organization_id IS NOT NULL
            """,
            new { engagementId }, cancellationToken: ct)))?.Id;
    }

    /// <summary>Plans an ask, not yet made. The same open ask twice is one ask. Null when they are not a partner.</summary>
    public async Task<Guid?> AddAskAsync(Guid organizationId, NewAsk ask, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var org = await GetRowAsync(conn, tx, organizationId, ct, forUpdate: true);
        if (org?.Stage is null || NeverContact.Matches(org.Name, org.Website)) return null;

        var id = await FindOrAddAskAsync(conn, tx, organizationId, ask, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    /// <summary>
    /// Records what happened: onto the timeline, and the ask, the stage and
    /// the owner move to match (<see cref="PartnerRules"/>). All of it or none.
    /// </summary>
    public async Task<RecordResult> RecordAsync(
        Guid organizationId, PartnerEntry entry, Guid? by, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        // Locked, so the same form sent twice is answered one after the other.
        var org = await GetRowAsync(conn, tx, organizationId, ct, forUpdate: true);
        if (org?.Stage is not { } stage) return new RecordResult.NotFound();
        if (NeverContact.Matches(org.Name, org.Website))
            return new RecordResult.Refused("PhillyPause does not contact this organisation.");

        var note = Blank(entry.Note);
        if (entry.Step == PartnerStep.Note && note is null)
            return new RecordResult.Refused("Say what happened.");

        var askId = entry.AskId;
        if (askId is null && entry.NewAsk is { } wanted)
            askId = await FindOrAddAskAsync(conn, tx, organizationId, wanted, ct);
        if (askId is null && entry.Step != PartnerStep.Note)
            return new RecordResult.Refused("Say which ask this is about.");

        if (askId is not null)
        {
            var ask = await conn.QuerySingleOrDefaultAsync<AskRow>(new CommandDefinition(
                """
                SELECT status, followed_up_at IS NOT NULL AS followed_up FROM crm_engagements
                WHERE id = @askId AND organization_id = @organizationId AND ask_rung IS NOT NULL AND NOT is_deleted
                """,
                new { askId, organizationId }, tx, cancellationToken: ct));
            if (ask is null) return new RecordResult.NotFound();

            switch (PartnerRules.Apply(ask.Status, ask.FollowedUp, entry.Step))
            {
                case AskMove.Refused no:
                    return new RecordResult.Refused(no.Why);

                case AskMove.To to:
                    await conn.ExecuteAsync(new CommandDefinition(
                        """
                        UPDATE crm_engagements
                        SET status         = @status,
                            asked_at       = CASE WHEN @asked    THEN @at ELSE asked_at END,
                            followed_up_at = CASE WHEN @followed THEN @at ELSE followed_up_at END,
                            replied_at     = CASE WHEN @replied  THEN @at ELSE replied_at END
                        WHERE id = @askId
                        """,
                        new
                        {
                            askId, status = (int)to.Status, asked = to.SetsAsked, followed = to.SetsFollowedUp,
                            replied = to.SetsReplied, at = entry.At.ToUniversalTime()
                        }, tx, cancellationToken: ct));
                    break;
            }
        }

        // A stopped ask is a decision, not a call or a message.
        var how = entry.Step == PartnerStep.NoReply ? InteractionKind.Note : entry.How;
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO crm_interactions (organization_id, contact_id, engagement_id, kind, occurred_at, body, logged_by)
            VALUES (@organizationId, @ContactId, @askId, @kind, @at, @body, @by)
            """,
            new
            {
                organizationId, entry.ContactId, askId, kind = (int)how, at = entry.At.ToUniversalTime(), by,
                body = entry.Step == PartnerStep.Note ? note : $"{PartnerText.Step(entry.Step)}.{(note is null ? "" : $"\n\n{note}")}"
            }, tx, cancellationToken: ct));

        // Whoever is first to write to a partner nobody has takes them on.
        var takes = org.OwnerId is null && by is not null && entry.Step is PartnerStep.Wrote or PartnerStep.FollowedUp;
        await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE crm_organizations
            SET stage = @stage, owner_id = CASE WHEN @takes THEN @by ELSE owner_id END
            WHERE id = @organizationId
            """,
            new { organizationId, stage = (int)PartnerRules.StageAfter(stage, entry.Step), takes, by },
            tx, cancellationToken: ct));

        await tx.CommitAsync(ct);
        return new RecordResult.Recorded(askId, takes);
    }

    /// <summary>
    /// The kit's "then stop": closes as No reply every ask whose day has come
    /// (<see cref="PartnerRules.ClosesOn"/>), and says so on the timeline. An
    /// answer that comes later opens it again. Returns how many it closed.
    /// </summary>
    public async Task<int> CloseUnansweredAsync(DateOnly today, CancellationToken ct = default)
    {
        IReadOnlyList<PartnerAsk> waiting;
        await using (var conn = await db.OpenConnectionAsync(ct))
        {
            waiting = (await conn.QueryAsync<PartnerAsk>(new CommandDefinition(
                AskSelect +
                """
                 AND e.status = @asked
                 AND EXISTS (SELECT 1 FROM crm_organizations o
                              WHERE o.id = e.organization_id AND o.stage IS NOT NULL AND NOT o.is_deleted)
                """,
                new { zone = Organisation.TimeZone, asked = (int)EngagementStatus.Outreach }, cancellationToken: ct))).AsList();
        }

        var closed = 0;
        foreach (var ask in waiting.Where(a => PartnerRules.ClosesOn(a) <= today))
        {
            var why = ask.FollowedUpOn?.AddDays(PartnerRules.FollowUpDays) <= today
                ? "A week has passed since the follow-up."
                : "The event is over.";

            // Recorded like any other step, so one answered a moment ago is refused rather than closed.
            var result = await RecordAsync(
                ask.OrganizationId,
                new PartnerEntry(PartnerStep.NoReply, ask.Id, null, InteractionKind.Note, why, DateTimeOffset.UtcNow), by: null, ct);
            if (result is RecordResult.Recorded) closed++;
        }

        return closed;
    }

    /// <summary>What the site has closed since <paramref name="since"/> and nobody has answered since.</summary>
    public async Task<IReadOnlyList<ClosedAsk>> GetClosedByItselfAsync(DateTimeOffset since, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<ClosedAsk>(new CommandDefinition(
            """
            SELECT e.id AS ask_id, o.id AS partner_id, o.name, o.owner_id, e.ask_rung, a.title AS activity_title
            FROM crm_engagements e
            JOIN crm_organizations o ON o.id = e.organization_id AND NOT o.is_deleted
            LEFT JOIN activities a   ON a.id = e.activity_id
            WHERE e.ask_rung IS NOT NULL AND NOT e.is_deleted AND e.status = @noReply
              -- Nobody logged it, so the site did.
              AND EXISTS (SELECT 1 FROM crm_interactions i
                           WHERE i.engagement_id = e.id AND i.logged_by IS NULL AND i.kind = @note AND i.occurred_at >= @since)
            ORDER BY lower(o.name)
            """,
            new { noReply = (int)EngagementStatus.NoReply, note = (int)InteractionKind.Note, since = since.ToUniversalTime() },
            cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>
    /// What <paramref name="organizerId"/>'s Monday email says.
    /// <paramref name="ledWith"/> are the slugs of events the site leads with.
    /// </summary>
    public async Task<PartnerWeek> GetWeekAsync(
        Guid organizerId, IReadOnlyCollection<string> ledWith, DateTimeOffset now, CancellationToken ct = default)
    {
        var partners = await GetPartnersAsync(ct);
        var about = PartnerWeek.EventFor(await GetEventsAsync(ct), partners, ledWith, now);
        var board = about is null ? [] : await GetBoardAsync(about.Id, ct);
        var closed = await GetClosedByItselfAsync(now.AddDays(-PartnerWeek.Days), ct);

        await using var conn = await db.OpenConnectionAsync(ct);
        var organizers = (await conn.QueryAsync<Guid>(new CommandDefinition(
            "SELECT id FROM volunteers WHERE role >= @organizer AND NOT is_deleted",
            new { organizer = (int)VolunteerRole.Organizer }, cancellationToken: ct))).ToHashSet();

        return PartnerWeek.For(organizerId, organizers, partners, closed, about,
            about?.StartsAt is { } starts ? LocalTime.Day(starts) : null, board, LocalTime.Day(now));
    }

    /// <summary>
    /// Puts right an ask recorded wrongly, dates included: back to To ask, it
    /// has not been asked; back to Asked, it has not been answered.
    /// </summary>
    public async Task<bool> CorrectAskAsync(
        Guid organizationId, Guid askId, EngagementStatus status, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE crm_engagements
            SET status         = @status,
                asked_at       = CASE WHEN @status = 0 THEN NULL WHEN @status = 1 THEN COALESCE(asked_at, now()) ELSE asked_at END,
                followed_up_at = CASE WHEN @status = 0 THEN NULL ELSE followed_up_at END,
                replied_at     = CASE WHEN @status IN (0, 1) THEN NULL ELSE replied_at END
            WHERE id = @askId AND organization_id = @organizationId AND ask_rung IS NOT NULL AND NOT is_deleted
            """,
            new { askId, organizationId, status = (int)status }, cancellationToken: ct)) > 0;
    }

    private static async Task<PartnerRow?> GetRowAsync(
        NpgsqlConnection conn, NpgsqlTransaction? tx, Guid organizationId, CancellationToken ct, bool forUpdate = false) =>
        await conn.QuerySingleOrDefaultAsync<PartnerRow>(new CommandDefinition(
            "SELECT name, website, stage, owner_id FROM crm_organizations WHERE id = @organizationId AND NOT is_deleted"
            + (forUpdate ? " FOR UPDATE" : string.Empty),
            new { organizationId }, tx, cancellationToken: ct));

    private static async Task<Guid> FindOrAddAskAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid organizationId, NewAsk ask, CancellationToken ct)
    {
        var open = await conn.QueryFirstOrDefaultAsync<IdRow>(new CommandDefinition(
            """
            SELECT id FROM crm_engagements
            WHERE organization_id = @organizationId AND ask_rung = @rung AND NOT is_deleted
              AND activity_id IS NOT DISTINCT FROM @ActivityId AND status NOT IN (4, 6, 7)
            ORDER BY created_at LIMIT 1
            """,
            new { organizationId, rung = (int)ask.Rung, ask.ActivityId }, tx, cancellationToken: ct));
        if (open is not null) return open.Id;

        var activity = ask.ActivityId is null
            ? null
            : await conn.ExecuteScalarAsync<string?>(new CommandDefinition(
                "SELECT title FROM activities WHERE id = @ActivityId", new { ask.ActivityId }, tx, cancellationToken: ct));

        return await conn.ExecuteScalarAsync<Guid>(new CommandDefinition(
            """
            INSERT INTO crm_engagements (organization_id, title, status, ask_rung, activity_id)
            VALUES (@organizationId, @title, @status, @rung, @ActivityId)
            RETURNING id
            """,
            new
            {
                organizationId, title = PartnerText.AskTitle(ask.Rung, activity),
                status = (int)EngagementStatus.Draft, rung = (int)ask.Rung, ask.ActivityId
            }, tx, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<OrganizationLink>> GetLinksAsync(Guid organizationId, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<OrganizationLink>(new CommandDefinition(
            """
            SELECT l.id, true AS outgoing, l.connection,
                   l.to_organization_id AS other_id, COALESCE(t.name, l.to_name) AS other_name,
                   t.stage AS other_stage, l.source_url
            FROM crm_organization_links l
            LEFT JOIN crm_organizations t ON t.id = l.to_organization_id
            WHERE l.from_organization_id = @organizationId AND NOT l.is_deleted
            UNION ALL
            SELECT l.id, false, l.connection,
                   l.from_organization_id, COALESCE(f.name, l.from_name),
                   f.stage, l.source_url
            FROM crm_organization_links l
            LEFT JOIN crm_organizations f ON f.id = l.from_organization_id
            WHERE l.to_organization_id = @organizationId AND NOT l.is_deleted
            ORDER BY other_name
            """,
            new { organizationId }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>Who joined through a code, newest first. Someone deleted since is left out by name, not by count.</summary>
    public async Task<IReadOnlyList<ReferredMember>> GetReferredAsync(string trackingCode, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<ReferredMember>(new CommandDefinition(
            """
            SELECT id, display_name, created_at AS joined_at, email_verified_at IS NOT NULL AS confirmed
            FROM volunteers
            WHERE source = @trackingCode AND NOT is_deleted
            ORDER BY created_at DESC
            """,
            new { trackingCode }, cancellationToken: ct));
        return rows.AsList();
    }

    /// <summary>Confirmed members, split by what brought them: a partner's code, another code, or none.</summary>
    public async Task<MemberGoal> GetGoalAsync(CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        return await conn.QuerySingleAsync<MemberGoal>(new CommandDefinition(
            """
            WITH confirmed AS (
                SELECT v.source,
                       EXISTS (SELECT 1 FROM crm_organizations o
                                WHERE o.tracking_code = v.source AND NOT o.is_deleted) AS partner
                FROM volunteers v
                WHERE v.email_verified_at IS NOT NULL AND NOT v.is_deleted
            )
            SELECT count(*)::int                                                    AS confirmed,
                   (count(*) FILTER (WHERE partner))::int                          AS via_partners,
                   (count(*) FILTER (WHERE source IS NOT NULL AND NOT partner))::int AS via_other_codes,
                   (count(*) FILTER (WHERE source IS NULL))::int                   AS no_code
            FROM confirmed
            """,
            cancellationToken: ct));
    }

    // --- import ------------------------------------------------------------

    /// <summary>
    /// A list of partners and how they know each other, as tab-separated or CSV
    /// text, each with its header row. No page calls this: a list comes in
    /// rarely, on request, and is loaded by hand (MANYHANDS.md, "Partner
    /// outreach"). Safe to run again: an
    /// organization is found by name, and what an organizer has already set on
    /// it is kept. Email addresses in the Contact channel become people to
    /// write to. Organisations on <see cref="NeverContact"/> are refused.
    /// </summary>
    public async Task<PartnerImportReport> ImportAsync(
        string? partnersText, string? linksText, Guid? importedBy, CancellationToken ct = default)
    {
        var refused = new List<string>();
        var problems = new List<string>();
        int added = 0, updated = 0, linksAdded = 0, peopleAdded = 0;

        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        var partners = DelimitedText.Parse(partnersText);
        if (partners.Count > 0)
        {
            var columns = Columns(partners[0]);
            if (!columns.ContainsKey("organization"))
            {
                problems.Add("The partners' first row needs an Organization heading.");
            }
            else
            {
                foreach (var row in partners.Skip(1))
                {
                    string? Cell(string heading) =>
                        columns.TryGetValue(heading, out var i) && i < row.Length ? Blank(row[i]) : null;

                    var name = Cell("organization");
                    if (name is null) continue;

                    var link = Cell("link");
                    if (NeverContact.Matches(name, link))
                    {
                        refused.Add(name);
                        continue;
                    }

                    var category = Cell("category");
                    var existing = await FindOrganizationAsync(conn, tx, name, ct);
                    var code = PartnerSheet.Code(Cell("tracking code"));
                    if (code is not null && await CodeHolderAsync(conn, tx, code, ct) is Guid holder && holder != existing)
                    {
                        problems.Add($"{name}: the code {code} belongs to another organization, so it was left off.");
                        code = null;
                    }

                    var status = PartnerSheet.Status(Cell("status")) ?? OutreachStatus.NotContacted;
                    var channel = Cell("contact channel");
                    var values = new
                    {
                        id = existing,
                        kind = (int)PartnerSheet.KindFor(category),
                        name,
                        notes = Cell("notes"),
                        link,
                        importedBy,
                        priority = PartnerSheet.Priority(Cell("priority")),
                        stage = (int)PartnerSheet.StageFor(status),
                        audience = (int)PartnerSheet.AudienceFor(category),
                        category,
                        code,
                        channel,
                        foundVia = Cell("found via"),
                        why = Cell("why they fit")
                    };

                    Guid id;
                    var newlyPartner = true;
                    if (existing is null)
                    {
                        id = await conn.ExecuteScalarAsync<Guid>(new CommandDefinition(
                            """
                            INSERT INTO crm_organizations
                                (kind, name, description, website, created_by, priority, stage, audience,
                                 category, tracking_code, contact_channel, found_via, why_they_fit)
                            VALUES (@kind, @name, @notes, @link, @importedBy, @priority, @stage, @audience,
                                    @category, @code, @channel, @foundVia, @why)
                            RETURNING id
                            """,
                            values, tx, cancellationToken: ct));
                        added++;
                    }
                    else
                    {
                        id = existing.Value;
                        newlyPartner = (await GetRowAsync(conn, tx, id, ct))?.Stage is null;

                        // What an organizer has set wins over the sheet: only blanks are filled.
                        await conn.ExecuteAsync(new CommandDefinition(
                            """
                            UPDATE crm_organizations
                            SET description     = COALESCE(description, @notes),
                                website         = COALESCE(website, @link),
                                priority        = COALESCE(priority, @priority),
                                stage           = COALESCE(stage, @stage),
                                audience        = COALESCE(audience, @audience),
                                category        = COALESCE(category, @category),
                                tracking_code   = COALESCE(tracking_code, @code),
                                contact_channel = COALESCE(contact_channel, @channel),
                                found_via       = COALESCE(found_via, @foundVia),
                                why_they_fit    = COALESCE(why_they_fit, @why)
                            WHERE id = @id
                            """,
                            values, tx, cancellationToken: ct));
                        updated++;
                    }

                    // The sheet says they were contacted before they were here.
                    if (newlyPartner && PartnerSheet.AskStatusFor(status) is { } standing)
                        await AddAskFromSheetAsync(conn, tx, id, status, standing, ct);

                    foreach (var email in PartnerSheet.EmailsIn(channel))
                        peopleAdded += await AddGeneralAddressAsync(conn, tx, id, email, ct);
                }
            }
        }

        var links = DelimitedText.Parse(linksText);
        if (links.Count > 0)
        {
            var columns = Columns(links[0]);
            if (!columns.ContainsKey("from") || !columns.ContainsKey("to") || !columns.ContainsKey("connection"))
            {
                problems.Add("The links' first row needs From, Connection and To headings.");
            }
            else
            {
                foreach (var row in links.Skip(1))
                {
                    string? Cell(string heading) =>
                        columns.TryGetValue(heading, out var i) && i < row.Length ? Blank(row[i]) : null;

                    var from = Cell("from");
                    var to = Cell("to");
                    var connection = Cell("connection");
                    if (from is null || to is null || connection is null) continue;
                    if (NeverContact.Matches(from) || NeverContact.Matches(to)) continue;

                    var fromId = await FindLinkEndAsync(conn, tx, from, ct);
                    var toId = await FindLinkEndAsync(conn, tx, to, ct);
                    if (fromId is null && toId is null)
                    {
                        problems.Add($"Link left out, neither end is an organization here: {from} {connection} {to}.");
                        continue;
                    }

                    var link = new { fromId, from, connection, toId, to, source = Cell("source") };

                    // Already here, perhaps from before one of its ends was:
                    // an end kept by name becomes the organization it names.
                    var known = await conn.ExecuteAsync(new CommandDefinition(
                        """
                        UPDATE crm_organization_links
                        SET from_organization_id = COALESCE(from_organization_id, @fromId),
                            from_name            = CASE WHEN COALESCE(from_organization_id, @fromId) IS NULL THEN from_name END,
                            to_organization_id   = COALESCE(to_organization_id, @toId),
                            to_name              = CASE WHEN COALESCE(to_organization_id, @toId) IS NULL THEN to_name END
                        WHERE NOT is_deleted
                          AND lower(connection) = lower(@connection)
                          AND (from_organization_id = @fromId OR lower(from_name) = lower(@from))
                          AND (to_organization_id = @toId OR lower(to_name) = lower(@to))
                        """,
                        link, tx, cancellationToken: ct));
                    if (known > 0) continue;

                    linksAdded += await conn.ExecuteAsync(new CommandDefinition(
                        """
                        INSERT INTO crm_organization_links
                            (from_organization_id, from_name, connection, to_organization_id, to_name, source_url)
                        VALUES (@fromId, CASE WHEN @fromId::uuid IS NULL THEN @from END, @connection,
                                @toId, CASE WHEN @toId::uuid IS NULL THEN @to END, @source)
                        """,
                        link, tx, cancellationToken: ct));
                }
            }
        }

        await tx.CommitAsync(ct);
        return new PartnerImportReport(added, updated, linksAdded, peopleAdded, refused, problems);
    }

    private static Dictionary<string, int> Columns(string[] header)
    {
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < header.Length; i++)
        {
            // "Found via (org link)" is "found via": what is in brackets explains the heading.
            var heading = header[i];
            var bracket = heading.IndexOf('(', StringComparison.Ordinal);
            if (bracket > 0) heading = heading[..bracket];
            columns.TryAdd(heading.Trim().ToLowerInvariant(), i);
        }
        return columns;
    }

    private static async Task<Guid?> FindOrganizationAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string name, CancellationToken ct) =>
        (await conn.QueryFirstOrDefaultAsync<IdRow>(new CommandDefinition(
            """
            SELECT id FROM crm_organizations
            WHERE lower(name) = lower(@name) AND NOT is_deleted
            ORDER BY created_at LIMIT 1
            """,
            new { name }, tx, cancellationToken: ct)))?.Id;

    /// <summary>
    /// One end of a link. The sheet writes these names without what is in
    /// brackets on its Partners tab, so failing an exact match the bare name
    /// will do, as long as it can only mean one organization.
    /// </summary>
    private static async Task<Guid?> FindLinkEndAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string name, CancellationToken ct)
    {
        if (await FindOrganizationAsync(conn, tx, name, ct) is Guid exact) return exact;

        var matches = (await conn.QueryAsync<IdRow>(new CommandDefinition(
            """
            SELECT id FROM crm_organizations
            WHERE lower(trim(split_part(name, '(', 1))) = lower(@bare) AND NOT is_deleted
            LIMIT 2
            """,
            new { bare = PartnerSheet.BareName(name) }, tx, cancellationToken: ct))).AsList();
        return matches.Count == 1 ? matches[0].Id : null;
    }

    /// <summary>
    /// A general address as someone to write to. Once only, whatever became
    /// of it: an address an organizer removed stays removed.
    /// </summary>
    private static async Task<int> AddGeneralAddressAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid organizationId, string email, CancellationToken ct) =>
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO crm_contacts (organization_id, full_name, email)
            SELECT @organizationId, @name, @email
            WHERE NOT EXISTS (
                SELECT 1 FROM crm_contacts c
                WHERE c.organization_id = @organizationId AND lower(c.email) = @email)
            """,
            new { organizationId, name = PartnerText.GeneralAddress, email }, tx, cancellationToken: ct));

    /// <summary>The ask behind a sheet that says someone was already contacted, dated today for want of better.</summary>
    private static async Task AddAskFromSheetAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, Guid organizationId, OutreachStatus sheet, EngagementStatus status,
        CancellationToken ct)
    {
        var rung = sheet == OutreachStatus.CoHosting ? AskRung.CoHost : AskRung.Share;
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO crm_engagements (organization_id, title, status, ask_rung, asked_at, followed_up_at, replied_at)
            VALUES (@organizationId, @title, @status, @rung, now(),
                    CASE WHEN @followedUp THEN now() END, CASE WHEN @replied THEN now() END)
            """,
            new
            {
                organizationId, title = PartnerText.AskTitle(rung, null), status = (int)status, rung = (int)rung,
                followedUp = sheet is OutreachStatus.FollowedUp or OutreachStatus.NoReply,
                replied = sheet is OutreachStatus.Replied or OutreachStatus.Sharing or OutreachStatus.CoHosting or OutreachStatus.Declined
            }, tx, cancellationToken: ct));
    }

    private static async Task<Guid?> CodeHolderAsync(
        NpgsqlConnection conn, NpgsqlTransaction tx, string code, CancellationToken ct) =>
        (await conn.QueryFirstOrDefaultAsync<IdRow>(new CommandDefinition(
            "SELECT id FROM crm_organizations WHERE tracking_code = @code AND NOT is_deleted",
            new { code }, tx, cancellationToken: ct)))?.Id;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
