using System.Globalization;
using System.Text;
using ManyHands.Core;
using ManyHands.Data;

namespace Website.Portal.Volunteer;

/// <summary>The team's downloads: who came to what, and who has joined.</summary>
public static class TeamEndpoints
{
    public const string ParticipationPath = "/team/participation.csv";

    public const string MembersPath = "/team/members.csv";

    public const string PartnersPath = "/team/partners.csv";

    /// <summary>Where the mail provider posts outreach replies.</summary>
    public const string InboundMailPath = "/team/mail/inbound";

    public const string InboundTokenHeader = "X-Inbound-Token";

    public static IEndpointRouteBuilder MapTeamEndpoints(this IEndpointRouteBuilder app)
    {
        // Replies to outreach mail, posted by whatever receives mail for the
        // outreach address (a Cloudflare Email Worker, or a provider's inbound
        // webhook), as JSON with the shared secret in a header. No secret
        // configured means the webhook is off, not open.
        app.MapPost(InboundMailPath, async (
            HttpContext http,
            InboundMailPayload payload,
            ManyHands.Data.Email.OutreachEmail outreach,
            Microsoft.Extensions.Options.IOptions<ManyHands.Data.Email.EmailOptions> options,
            CancellationToken ct) =>
        {
            // A machine is asking, so it gets a bare status, not the site's
            // not-found page re-run as a POST.
            if (http.Features.Get<Microsoft.AspNetCore.Diagnostics.IStatusCodePagesFeature>() is { } pages)
                pages.Enabled = false;

            if (string.IsNullOrWhiteSpace(options.Value.InboundSecret)) return Results.NotFound();
            if (!SameSecret(http.Request.Headers[InboundTokenHeader].ToString(), options.Value.InboundSecret))
                return Results.Unauthorized();

            var stored = await outreach.ReceiveAsync(new ManyHands.Data.Email.InboundEmail(
                payload.From ?? string.Empty, payload.To ?? string.Empty, payload.Subject ?? string.Empty,
                payload.Text ?? string.Empty, payload.MessageId, payload.InReplyTo, payload.ReceivedAt), ct);

            // Anything understood is a 200, so the sender does not retry it forever.
            return stored is null
                ? Results.BadRequest(new { error = "from and to are required" })
                : Results.Ok(new { stored = true, stored.ConversationId, stored.NeedsTriage });
        })
        .DisableAntiforgery();

        // CSV on purpose: every organizer can open one, and it is where any
        // report ends up anyway.
        app.MapGet(ParticipationPath, async (ReportingRepository reporting, CancellationToken ct) =>
        {
            var rows = await reporting.GetParticipationAsync(ct);
            var csv = Csv.Build(
                ["Volunteer", "Email", "Activity", "Types", "Starts (Eastern)", "Status", "Checked in"],
                rows.Select(r => new[]
                {
                    r.DisplayName, r.Email ?? string.Empty, r.Title, r.Types,
                    r.StartsAt is { } s ? LocalTime.ToLocal(s).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : string.Empty,
                    r.Status.ToString(),
                    r.CheckedInAt is null ? "no" : "yes"
                }));

            return File(csv, "participation.csv");
        })
        .RequireAuthorization(TeamPolicies.Organizer);

        // The members page as a file, newest first like the page, for the
        // same organizers who can see the page.
        app.MapGet(MembersPath, async (VolunteerRepository volunteers, CancellationToken ct) =>
        {
            var members = await volunteers.GetMembersAsync(ct);
            var csv = Csv.Build(
                ["Name", "Email", "Joined (Eastern)", "Came via", "Status", "Role", "Likes doing"],
                members.OrderByDescending(m => m.CreatedAt).Select(m => new[]
                {
                    m.DisplayName, m.Email ?? string.Empty,
                    LocalTime.ToLocal(m.CreatedAt).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    m.Source ?? string.Empty,
                    m.Status, m.Role.ToString(), string.Join(", ", m.Interests)
                }));

            return File(csv, "members.csv");
        })
        .RequireAuthorization(TeamPolicies.Organizer);

        // The partners page as a file. Its headings are the Partner Tracker
        // sheet's wherever the two hold the same thing.
        app.MapGet(PartnersPath, async (PartnerRepository partners, CancellationToken ct) =>
        {
            var today = Show.Today();
            var rows = await partners.GetPartnersAsync(ct);
            var csv = Csv.Build(
                ["Organization", "Priority", "Stage", "Owner", "Category", "Audience", "Contact channel", "Tracking code", "Brought", "Confirmed", "Next step"],
                rows.Select(p => new[]
                {
                    p.Name, p.Priority ?? string.Empty, PartnerText.Stage(p.Stage), p.OwnerName ?? string.Empty, p.Category ?? string.Empty,
                    p.Audience is { } audience ? PartnerText.Audience(audience) : string.Empty,
                    p.ContactChannel ?? string.Empty, p.TrackingCode ?? string.Empty,
                    p.Members.ToString(CultureInfo.InvariantCulture), p.ConfirmedMembers.ToString(CultureInfo.InvariantCulture),
                    PartnerText.Next(p.NextOn(today), Show.Day)
                }));

            return File(csv, "partners.csv");
        })
        .RequireAuthorization(TeamPolicies.Organizer);

        // The outreach log: who contacted which official, how, and when.
        app.MapGet(ManyHandsPaths.TeamOutreachCsv, async (OutreachRepository outreach, CancellationToken ct) =>
        {
            var rows = await outreach.RecentAsync(limit: 10_000, ct);
            var csv = Csv.Build(
                ["When (Eastern)", "Volunteer", "Official", "Channel", "Outcome", "Note"],
                rows.Select(r => new[]
                {
                    LocalTime.ToLocal(r.OccurredAt).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    r.VolunteerName ?? "(not signed in)",
                    r.OfficialName,
                    r.Channel.Label(),
                    r.Outcome?.Label() ?? string.Empty,
                    r.Note ?? string.Empty
                }));

            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(),
                "text/csv", "outreach.csv");
        })
        .RequireAuthorization(TeamPolicies.Organizer);

        return app;
    }

    // With a byte-order mark, so Excel reads the file as UTF-8 and a name with an accent survives.
    private static IResult File(string csv, string name) =>
        Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv", name);

    /// <summary>Constant time: a shared secret must not leak through how long the comparison takes.</summary>
    internal static bool SameSecret(string presented, string expected)
    {
        var a = Encoding.UTF8.GetBytes(presented);
        var b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(a, b);
    }
}

/// <summary>What the inbound webhook accepts.</summary>
public sealed record InboundMailPayload(
    string? From,
    string? To,
    string? Subject,
    string? Text,
    string? MessageId,
    string? InReplyTo,
    DateTimeOffset? ReceivedAt);

public static class Csv
{
    public static string Build(IEnumerable<string> headers, IEnumerable<IEnumerable<string>> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(',', headers.Select(Cell)));
        foreach (var row in rows) builder.AppendLine(string.Join(',', row.Select(Cell)));
        return builder.ToString();
    }

    /// <summary>
    /// Names and emails here were typed into public forms. A cell starting
    /// with =, +, - or @ is a formula to a spreadsheet, so it is defused with a
    /// leading apostrophe before an organizer opens the file.
    /// </summary>
    public static string Cell(string value)
    {
        if (value.Length == 0) return value;

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;

        var quote = value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r');
        return quote ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
