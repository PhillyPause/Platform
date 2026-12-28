namespace ManyHands.Core;

// Partner outreach, from the Outreach Kit: organisations we ask to share
// PhillyPause with their members. One light ask per message, one follow-up
// after seven days, then stop; partners share our link, and we never import
// anyone's list. A partner is a CRM organization with a stage (PartnerStage);
// what we ask of one is a PartnerAsk.

/// <summary>The Partner Tracker sheet's Status column. Only the import reads it: see <see cref="PartnerSheet"/>.</summary>
public enum OutreachStatus
{
    NotContacted = 0,
    Contacted = 1,
    FollowedUp = 2,
    Replied = 3,
    Sharing = 4,
    CoHosting = 5,
    Declined = 6,
    /// <summary>No reply a week after the one follow-up: we stop, as the kit says.</summary>
    NoReply = 7
}

/// <summary>Who a partner is to us, which picks the email template that fits them.</summary>
public enum Audience
{
    /// <summary>AI-risk, EA and rationalist groups.</summary>
    AiRisk = 0,
    /// <summary>Unions and professional guilds.</summary>
    Labor = 1,
    /// <summary>Campus clubs and academic centres.</summary>
    Campus = 2,
    /// <summary>Libraries, faith communities and civic groups.</summary>
    Civic = 3,
    /// <summary>Parent groups.</summary>
    Parents = 4
}

/// <summary>The ask ladder, one rung at a time.</summary>
public enum AskRung
{
    Share = 0,
    Table = 1,
    Speaker = 2,
    CoHost = 3,
    SharedAction = 4
}

/// <summary>One partner, for the list: who they are, whose they are, and what is being asked of them.</summary>
public sealed record PartnerSummary(
    Guid Id,
    string Name,
    string? Priority,
    PartnerStage Stage,
    Guid? OwnerId,
    string? OwnerName,
    Audience? Audience,
    string? Category,
    string? TrackingCode,
    string? ContactChannel,
    int People,
    int Members,
    int ConfirmedMembers,
    DateTimeOffset? LastTouchAt)
{
    public IReadOnlyList<PartnerAsk> Asks { get; init; } = [];

    public NextStep NextOn(DateOnly today) =>
        PartnerRules.Next(Stage, Asks, PartnerRules.KnowWhereToWrite(People, ContactChannel), today);
}

/// <summary>A partner on the board for one event: the ask there is, or the one there could be.</summary>
public sealed record PartnerCard(
    Guid OrganizationId,
    string Name,
    string? Priority,
    PartnerStage Stage,
    Guid? OwnerId,
    string? OwnerName,
    string? ContactChannel,
    int People,
    /// <summary>Signed up for this event through their link.</summary>
    int SignedUp)
{
    /// <summary>Null when nothing has been asked of them for this event yet.</summary>
    public PartnerAsk? Ask { get; init; }

    /// <summary>
    /// An open ask that is not for this event. One ask at a time: it comes
    /// first, so the card says so rather than suggesting a second.
    /// </summary>
    public PartnerAsk? Elsewhere { get; init; }

    public EngagementStatus Status => Ask?.Status ?? EngagementStatus.Draft;

    public NextStep NextOn(DateOnly today)
    {
        var knowWhere = PartnerRules.KnowWhereToWrite(People, ContactChannel);
        return (Ask ?? Elsewhere) is { } ask
            ? PartnerRules.Next(ask, knowWhere, today)
            : PartnerRules.Next(Stage, [], knowWhere, today);
    }
}

/// <summary>What is held about a partner, on its page.</summary>
public sealed record PartnerDetails(
    Guid Id,
    string? Priority,
    PartnerStage? Stage,
    Guid? OwnerId,
    string? OwnerName,
    Audience? Audience,
    string? Category,
    string? TrackingCode,
    string? ContactChannel,
    string? FoundVia,
    string? WhyTheyFit);

/// <summary>How two organisations know each other, seen from one of them.</summary>
public sealed record OrganizationLink(
    Guid Id,
    bool Outgoing,
    string Connection,
    Guid? OtherId,
    string OtherName,
    /// <summary>Null when the other is not a partner, or not here at all.</summary>
    PartnerStage? OtherStage,
    string? SourceUrl);

/// <summary>Who joined through a partner's link.</summary>
public sealed record ReferredMember(Guid Id, string DisplayName, DateTimeOffset JoinedAt, bool Confirmed);

/// <summary>The path to 1,000 confirmed members, by where they came from.</summary>
public sealed record MemberGoal(int Confirmed, int ViaPartners, int ViaOtherCodes, int NoCode)
{
    public const int Target = 1000;
}

/// <summary>
/// Organisations PhillyPause never contacts. PauseAI US dropped its local
/// groups, PhillyPause among them, and there is no relationship to maintain
/// (CLAUDE.md). Nothing imports, suggests or emails them.
/// </summary>
public static class NeverContact
{
    private static readonly string[] Names = ["PauseAI US", "PauseAI-US", "Pause AI US"];
    private static readonly string[] Hosts = ["pauseai-us.org"];

    /// <summary>Whether an email address is one of theirs.</summary>
    public static bool MatchesAddress(string? address) =>
        address is not null
        && address.LastIndexOf('@') is >= 0 and var at
        && Matches(null, $"https://{address[(at + 1)..].Trim('>', ' ')}");

    public static bool Matches(string? name, string? website = null)
    {
        if (name is not null && Names.Any(n => string.Equals(n, name.Trim(), StringComparison.OrdinalIgnoreCase)))
            return true;

        return website is not null
               && Uri.TryCreate(website.Trim(), UriKind.Absolute, out var uri)
               && Hosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase)
                                 || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>The words organizers see for outreach, on the pages and in the files alike.</summary>
public static class PartnerText
{
    /// <summary>The name of a contact that is an organisation's own address and nobody in particular.</summary>
    public const string GeneralAddress = "General address";

    public static string Stage(PartnerStage stage) => stage switch
    {
        PartnerStage.New => "New",
        PartnerStage.InTouch => "In touch",
        PartnerStage.Helping => "Helping",
        PartnerStage.Partner => "Partner",
        _ => "Not now"
    };

    /// <summary>Where an ask stands: an engagement's status, in the words an ask uses.</summary>
    public static string AskStatus(EngagementStatus status) => status switch
    {
        EngagementStatus.Draft => "To ask",
        EngagementStatus.Outreach => "Asked",
        EngagementStatus.Scheduling or EngagementStatus.FollowUp => "Talking",
        EngagementStatus.Confirmed => "Said yes",
        EngagementStatus.Completed => "Done",
        EngagementStatus.Declined => "Said no",
        _ => "No reply"
    };

    public static string Audience(Audience audience) => audience switch
    {
        Core.Audience.AiRisk => "AI risk",
        Core.Audience.Labor => "Unions and guilds",
        Core.Audience.Campus => "Campus",
        Core.Audience.Civic => "Libraries, faith and civic",
        _ => "Parents"
    };

    public static string Rung(AskRung rung) => rung switch
    {
        AskRung.Share => "Share our link",
        AskRung.Table => "Table at their event",
        AskRung.Speaker => "A speaker slot",
        AskRung.CoHost => "Co-host an event",
        _ => "A shared action"
    };

    /// <summary>What an ask is called on a timeline: "Share our link: Regulate AI Now!!".</summary>
    public static string AskTitle(AskRung rung, string? eventTitle) =>
        string.IsNullOrWhiteSpace(eventTitle) ? Rung(rung) : $"{Rung(rung)}: {eventTitle}";

    public static string Step(PartnerStep step) => step switch
    {
        PartnerStep.Wrote => "We wrote to them",
        PartnerStep.FollowedUp => "We followed up",
        PartnerStep.Replied => "They replied",
        PartnerStep.SaidYes => "They said yes",
        PartnerStep.Happened => "It is done",
        PartnerStep.SaidNo => "They said no",
        PartnerStep.NoReply => "No reply, so this is closed",
        _ => "Something else"
    };

    public static string Channel(InteractionKind kind) => kind switch
    {
        InteractionKind.Note => "Just a note",
        InteractionKind.Call => "Phone",
        InteractionKind.Meeting => "In person",
        InteractionKind.SocialMedia => "Social media",
        InteractionKind.Message => "Meetup, Discord or Slack",
        InteractionKind.WebForm => "Their web form",
        _ => kind.ToString()
    };

    /// <summary>How long until an event: "33 days to go".</summary>
    public static string DaysTo(DateOnly on, DateOnly today) => (on.DayNumber - today.DayNumber) switch
    {
        < 0 => "over",
        0 => "today",
        1 => "tomorrow",
        var days => $"{days} days to go"
    };

    /// <summary>The next step in a few words. <paramref name="day"/> writes a date the page's way.</summary>
    public static string Next(NextStep next, Func<DateOnly, string> day) => next.Kind switch
    {
        NextKind.FindSomeone => "Find who to write to",
        NextKind.Ask or NextKind.AskForMore => next.Rung switch
        {
            AskRung.Table => "Ask to table at their event",
            AskRung.Speaker => "Ask for a speaker slot",
            AskRung.CoHost => "Ask them to co-host an event",
            AskRung.SharedAction => "Ask them to join a shared action",
            _ => "Ask them to share our link"
        },
        NextKind.FollowUp when next.IsDue => "Follow up now",
        NextKind.FollowUp when next.On is { } on => $"Follow up {day(on)}",
        NextKind.FollowUp => "Follow up in a week",
        NextKind.Close when next.On is { } on => $"Closes {day(on)} unless they answer",
        NextKind.Close => "Wait for an answer",
        NextKind.Answer => "Answer them",
        NextKind.MakeItHappen when next.On is { } on => $"Make it happen by {day(on)}",
        NextKind.MakeItHappen => "Make it happen",
        NextKind.MarkDone => "Thank them, and mark it done",
        _ => string.Empty
    };
}

/// <summary>Turning the Partner Tracker sheet's words into ours.</summary>
public static partial class PartnerSheet
{
    public static OutreachStatus? Status(string? label) => label?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "not contacted" => OutreachStatus.NotContacted,
        "contacted" => OutreachStatus.Contacted,
        "followed up" => OutreachStatus.FollowedUp,
        "replied" => OutreachStatus.Replied,
        "sharing / yes" or "sharing" or "yes" => OutreachStatus.Sharing,
        "co-hosting" or "cohosting" => OutreachStatus.CoHosting,
        "declined" => OutreachStatus.Declined,
        "no reply" => OutreachStatus.NoReply,
        _ => null
    };

    /// <summary>The stage a sheet's status amounts to. The migration that split the two (0006) says the same.</summary>
    public static PartnerStage StageFor(OutreachStatus status) => status switch
    {
        OutreachStatus.NotContacted => PartnerStage.New,
        OutreachStatus.Sharing => PartnerStage.Helping,
        OutreachStatus.CoHosting => PartnerStage.Partner,
        OutreachStatus.Declined => PartnerStage.NotNow,
        _ => PartnerStage.InTouch
    };

    /// <summary>Where the ask behind a sheet's status stands. Nobody not contacted has been asked anything.</summary>
    public static EngagementStatus? AskStatusFor(OutreachStatus status) => status switch
    {
        OutreachStatus.NotContacted => null,
        OutreachStatus.Contacted or OutreachStatus.FollowedUp => EngagementStatus.Outreach,
        OutreachStatus.Replied => EngagementStatus.Scheduling,
        OutreachStatus.Sharing or OutreachStatus.CoHosting => EngagementStatus.Confirmed,
        OutreachStatus.Declined => EngagementStatus.Declined,
        _ => EngagementStatus.NoReply
    };

    /// <summary>
    /// A name as the sheet's Org links tab writes it: "AI Safety Seeding
    /// Initiative" for "AI Safety Seeding Initiative (campus field-builders)".
    /// </summary>
    public static string BareName(string name)
    {
        var bracket = name.IndexOf('(', StringComparison.Ordinal);
        return (bracket > 0 ? name[..bracket] : name).Trim();
    }

    /// <summary>The email addresses in a Contact channel cell, such as "hello@example.org; Discord".</summary>
    public static IReadOnlyList<string> EmailsIn(string? contactChannel) =>
        string.IsNullOrWhiteSpace(contactChannel)
            ? []
            : [.. EmailPattern().Matches(contactChannel)
                .Select(m => m.Value.TrimEnd('.').ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)];

    [System.Text.RegularExpressions.GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+")]
    private static partial System.Text.RegularExpressions.Regex EmailPattern();

    public static string? Priority(string? label) =>
        label?.Trim().ToUpperInvariant() is "A" or "B" or "C" ? label.Trim().ToUpperInvariant() : null;

    /// <summary>Which template group a sheet category falls in; organizers can change it after.</summary>
    public static Audience AudienceFor(string? category)
    {
        var c = category?.ToLowerInvariant() ?? string.Empty;
        if (c.Contains("parent")) return Audience.Parents;
        if (c.Contains("ai safety") || c == "ea" || c.Contains("rationalist") || c.Contains("responsible tech"))
            return Audience.AiRisk;
        if (c.Contains("campus") || c.Contains("academic") || c.Contains("education")) return Audience.Campus;
        if (c.Contains("labor") || c.Contains("professional") || c.Contains("creative") || c.Contains("journalism"))
            return Audience.Labor;
        return Audience.Civic;
    }

    public static OrganizationKind KindFor(string? category)
    {
        var c = category?.ToLowerInvariant() ?? string.Empty;
        if (c.Contains("campus")) return OrganizationKind.CampusGroup;
        if (c.StartsWith("venue", StringComparison.Ordinal)) return OrganizationKind.Venue;
        if (c.StartsWith("media", StringComparison.Ordinal)) return OrganizationKind.MediaOutlet;
        return OrganizationKind.PartnerOrg;
    }

    /// <summary>"?src=newsguild", "src=newsguild" or "newsguild": the code, or null.</summary>
    public static string? Code(string? value)
    {
        var v = value?.Trim() ?? string.Empty;
        var at = v.IndexOf("src=", StringComparison.OrdinalIgnoreCase);
        return TrackingCode.Normalize(at >= 0 ? v[(at + 4)..] : v);
    }
}

/// <summary>
/// Rows of text pasted from a spreadsheet or saved as CSV: tab-separated when
/// copied from a sheet, comma-separated from a file, quotes either way.
/// </summary>
public static class DelimitedText
{
    public static IReadOnlyList<string[]> Parse(string? text)
    {
        var rows = new List<string[]>();
        if (string.IsNullOrWhiteSpace(text)) return rows;

        var end = text.IndexOfAny(['\r', '\n']);
        var firstLine = end < 0 ? text : text[..end];
        var separator = firstLine.Contains('\t') ? '\t' : ',';

        var row = new List<string>();
        var cell = new System.Text.StringBuilder();
        var quoted = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == separator) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                if (row.Exists(v => v.Length > 0)) rows.Add([.. row]);
                row.Clear();
            }
            else cell.Append(c);
        }

        row.Add(cell.ToString());
        if (row.Exists(v => v.Length > 0)) rows.Add([.. row]);
        return rows;
    }
}
