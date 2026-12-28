namespace ManyHands.Core;

/// <summary>Where one event's asks stand, over every partner on its board.</summary>
public sealed record PartnerTotals(int Partners, int Asked, int SaidYes, int SignedUp)
{
    /// <summary>Counted by partner: one asked for two things is still one partner.</summary>
    public static PartnerTotals Of(IEnumerable<PartnerCard> cards)
    {
        var partners = cards.GroupBy(c => c.OrganizationId).ToList();
        return new(
            partners.Count,
            partners.Count(p => p.Any(c => c.Status != EngagementStatus.Draft)),
            partners.Count(p => p.Any(c => c.Status is EngagementStatus.Confirmed or EngagementStatus.Completed)),
            partners.Sum(p => p.First().SignedUp));
    }
}

/// <summary>A partner that needs something from us in the next seven days, and what.</summary>
public sealed record WeekItem(Guid PartnerId, string Name, NextStep Next);

/// <summary>An ask the site closed by itself, because nobody answered.</summary>
public sealed record ClosedAsk(Guid AskId, Guid PartnerId, string Name, Guid? OwnerId, AskRung AskRung, string? ActivityTitle);

/// <summary>The event partners are being asked about now, and how that is going.</summary>
public sealed record WeekEvent(
    string Title,
    string Slug,
    DateOnly On,
    PartnerTotals Totals,
    /// <summary>The reader's own partners not asked about it yet, leaving out any still busy with another ask.</summary>
    int YoursToAsk,
    /// <summary>Partners on its board with nobody looking after them.</summary>
    int Nobodys);

/// <summary>
/// What an organizer's Monday email says: what their partners need this week,
/// what nobody's partners need, what the site closed, and how the event is
/// going. With none of those there is no email.
/// </summary>
public sealed record PartnerWeek(
    IReadOnlyList<WeekItem> Yours, IReadOnlyList<WeekItem> Nobodys, IReadOnlyList<ClosedAsk> Closed, WeekEvent? Event)
{
    public const int Days = 7;

    public bool IsEmpty => Yours.Count == 0 && Nobodys.Count == 0 && Closed.Count == 0 && Event is null;

    /// <param name="organizers">
    /// Everyone who can act on a partner. One looked after by somebody who no
    /// longer can is nobody's, or what it needs would reach no one.
    /// </param>
    /// <param name="on">The event's day; null when there is none to report on.</param>
    public static PartnerWeek For(
        Guid reader, IReadOnlySet<Guid> organizers, IReadOnlyList<PartnerSummary> partners, IReadOnlyList<ClosedAsk> closed,
        PartnerEvent? about, DateOnly? on, IReadOnlyList<PartnerCard> board, DateOnly today)
    {
        bool IsYours(Guid? owner) => owner == reader;
        bool IsNobodys(Guid? owner) => owner is not { } id || !organizers.Contains(id);

        IReadOnlyList<WeekItem> Needing(Func<Guid?, bool> whose) =>
        [
            .. partners
                .Where(p => whose(p.OwnerId))
                .Select(p => new WeekItem(p.Id, p.Name, p.NextOn(today)))
                .Where(i => IsThisWeek(i.Next, today))
                .OrderByDescending(i => i.Next.IsDue)
                .ThenBy(i => i.Next.On ?? today)
        ];

        var totals = PartnerTotals.Of(board);
        return new(
            Needing(IsYours),
            Needing(IsNobodys),
            [.. closed.Where(c => IsYours(c.OwnerId) || IsNobodys(c.OwnerId))],
            about is null || on is not { } day || totals.Partners == 0
                ? null
                : new(about.Title, about.Slug, day, totals,
                    YoursToAsk: board.Count(c => IsYours(c.OwnerId) && c is { Status: EngagementStatus.Draft, Elsewhere: null }),
                    Nobodys: board.Where(c => IsNobodys(c.OwnerId)).DistinctBy(c => c.OrganizationId).Count()));
    }

    /// <summary>
    /// The event worth reporting on: one still ahead that the site leads with,
    /// or that partners have been asked about. An ordinary Saturday's tabling
    /// is neither, so it does not bring an email every week.
    /// </summary>
    public static PartnerEvent? EventFor(
        IReadOnlyList<PartnerEvent> events, IReadOnlyList<PartnerSummary> partners, IReadOnlyCollection<string> ledWith,
        DateTimeOffset now)
    {
        var asked = partners.SelectMany(p => p.Asks).Select(a => a.ActivityId).ToHashSet();
        return events
            .Where(e => e.StartsAt > now && (ledWith.Contains(e.Slug) || asked.Contains(e.Id)))
            .OrderByDescending(e => ledWith.Contains(e.Slug))
            .ThenBy(e => e.StartsAt)
            .FirstOrDefault();
    }

    private static bool IsThisWeek(NextStep next, DateOnly today) =>
        next.IsDue || (next.Kind is NextKind.FollowUp or NextKind.MakeItHappen && next.On < today.AddDays(Days));
}
