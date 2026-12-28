namespace ManyHands.Core;

// A partner is a relationship; an ask is one thing asked of one partner,
// usually for one event. The two are kept apart so that an event ending
// closes its asks and leaves the relationship, its people and its history
// where they were. An ask is a CRM engagement with a rung of the ask ladder
// on it, so the timeline, tasks and mail that hang off engagements work for
// asks unchanged.

/// <summary>How we get on with a partner, whatever we happen to be asking of them.</summary>
public enum PartnerStage
{
    New = 0,
    InTouch = 1,
    /// <summary>They have said yes to something.</summary>
    Helping = 2,
    /// <summary>Set by a person: a standing partnership, not one favour.</summary>
    Partner = 3,
    /// <summary>Set by a person: leave them be, and off the board's To ask.</summary>
    NotNow = 4
}

/// <summary>What an organizer says happened. Recording one moves the ask; nothing else does.</summary>
public enum PartnerStep
{
    Wrote = 0,
    FollowedUp = 1,
    Replied = 2,
    SaidYes = 3,
    /// <summary>What they agreed to has been done.</summary>
    Happened = 4,
    SaidNo = 5,
    NoReply = 6,
    /// <summary>Anything else worth remembering. Moves nothing.</summary>
    Note = 7
}

/// <summary>One thing asked of one partner. Days are Philadelphia's.</summary>
public sealed record PartnerAsk(
    Guid Id,
    Guid OrganizationId,
    AskRung AskRung,
    EngagementStatus Status,
    /// <summary>What it is for; null for an ask that hangs on no event.</summary>
    Guid? ActivityId,
    string? ActivityTitle,
    DateOnly? ActivityOn,
    DateOnly? AskedOn,
    DateOnly? FollowedUpOn,
    DateOnly? RepliedOn,
    /// <summary>We wrote after they last did, so the next word is theirs.</summary>
    bool TheirTurn)
{
    public bool IsOpen => Status is not (EngagementStatus.Completed or EngagementStatus.Declined or EngagementStatus.NoReply);
}

/// <summary>An event partners can be asked to help with.</summary>
public sealed record PartnerEvent(Guid Id, string Title, string Slug, DateTimeOffset? StartsAt, string? Location = null);

/// <summary>What recording a step does to an ask: where it moves, or why it cannot.</summary>
public abstract record AskMove
{
    private AskMove() { }

    /// <summary>The ask's new place, and which of its dates the step sets.</summary>
    public sealed record To(EngagementStatus Status, bool SetsAsked = false, bool SetsFollowedUp = false, bool SetsReplied = false)
        : AskMove;

    /// <summary>The kit's rules, or plain sense, say no. <paramref name="Why"/> is for the organizer to read.</summary>
    public sealed record Refused(string Why) : AskMove;
}

public enum NextKind
{
    /// <summary>Nothing to do: they said no, never answered, or are being left be.</summary>
    Nothing,
    FindSomeone,
    Ask,
    /// <summary>The one follow-up, due on a day; or, once they have answered, a nudge.</summary>
    FollowUp,
    /// <summary>
    /// Nothing for us to do but wait. On its day the site closes the ask as
    /// No reply by itself (<see cref="PartnerRules.ClosesOn"/>).
    /// </summary>
    Close,
    Answer,
    MakeItHappen,
    /// <summary>They said yes and the event is over.</summary>
    MarkDone,
    /// <summary>One ask has worked: the next is a rung up.</summary>
    AskForMore
}

/// <summary>What to do next with a partner. <paramref name="IsDue"/> when it is waiting on us today.</summary>
public sealed record NextStep(NextKind Kind, DateOnly? On = null, bool IsDue = false, AskRung? Rung = null)
{
    public static NextStep None { get; } = new(NextKind.Nothing);
}

/// <summary>
/// The Outreach Kit's rules, worked out rather than typed: one ask at a time,
/// one follow-up a week later, then stop; a yes earns the next rung.
/// </summary>
public static class PartnerRules
{
    /// <summary>How long the kit waits before its one follow-up, and again before stopping.</summary>
    public const int FollowUpDays = 7;

    /// <summary>Where <paramref name="step"/> takes an ask that stands at <paramref name="status"/>.</summary>
    public static AskMove Apply(EngagementStatus status, bool followedUp, PartnerStep step)
    {
        if (step == PartnerStep.Note) return new AskMove.To(status);

        var closed = status is EngagementStatus.Completed or EngagementStatus.Declined or EngagementStatus.NoReply;

        return step switch
        {
            PartnerStep.Wrote => status switch
            {
                EngagementStatus.Draft => new AskMove.To(EngagementStatus.Outreach, SetsAsked: true),
                EngagementStatus.Outreach => new AskMove.Refused(
                    "They have already been asked this. If you wrote again, record it as a follow-up."),
                _ when closed => new AskMove.Refused("That ask is closed. Add a new one for something else."),
                // Writing back and forth once they have answered is just talking.
                _ => new AskMove.To(status, SetsFollowedUp: true)
            },

            PartnerStep.FollowedUp => status switch
            {
                EngagementStatus.Outreach when followedUp => new AskMove.Refused(
                    "They have had their one follow-up. The kit’s rule is to stop there."),
                EngagementStatus.Outreach => new AskMove.To(status, SetsFollowedUp: true),
                EngagementStatus.Draft => new AskMove.Refused("They have not been asked yet. Record the first message instead."),
                _ when closed => new AskMove.Refused("That ask is closed. Add a new one for something else."),
                _ => new AskMove.To(status, SetsFollowedUp: true)
            },

            // A late answer reopens an ask we had given up on.
            PartnerStep.Replied => status switch
            {
                EngagementStatus.Completed => new AskMove.To(status, SetsReplied: true),
                EngagementStatus.Confirmed => new AskMove.To(status, SetsReplied: true),
                _ => new AskMove.To(EngagementStatus.Scheduling, SetsReplied: true)
            },

            PartnerStep.SaidYes when status == EngagementStatus.Completed => new AskMove.Refused("That one is already done."),
            PartnerStep.SaidYes => new AskMove.To(EngagementStatus.Confirmed, SetsReplied: true),
            PartnerStep.Happened => new AskMove.To(EngagementStatus.Completed),

            PartnerStep.SaidNo when status == EngagementStatus.Completed => new AskMove.Refused("That one is already done."),
            PartnerStep.SaidNo => new AskMove.To(EngagementStatus.Declined, SetsReplied: true),

            PartnerStep.NoReply when status == EngagementStatus.Outreach => new AskMove.To(EngagementStatus.NoReply),
            _ => new AskMove.Refused("Only an ask still waiting for an answer can be closed as No reply.")
        };
    }

    /// <summary>
    /// What writing to them about an ask amounts to: the first message, the
    /// one follow-up, or just talking once they have answered. An ask that has
    /// ended with an answer takes a note, since thanking someone who said no is
    /// not asking again; one that ended without an answer takes nothing, and
    /// <see cref="Apply"/> says so.
    /// </summary>
    public static PartnerStep StepForWriting(EngagementStatus status) => status switch
    {
        EngagementStatus.Outreach or EngagementStatus.NoReply => PartnerStep.FollowedUp,
        EngagementStatus.Completed or EngagementStatus.Declined => PartnerStep.Note,
        _ => PartnerStep.Wrote
    };

    /// <summary>
    /// What hearing from them amounts to. Someone who said no and then writes
    /// "good luck" has not changed their mind; a person decides that.
    /// </summary>
    public static PartnerStep StepForHearing(EngagementStatus status) =>
        status is EngagementStatus.Declined ? PartnerStep.Note : PartnerStep.Replied;

    /// <summary>
    /// The stage after a step. It moves forward by itself, up to Helping, and
    /// never back; Partner stays. Being in touch again ends Not now.
    /// </summary>
    public static PartnerStage StageAfter(PartnerStage stage, PartnerStep step)
    {
        var reached = step switch
        {
            PartnerStep.SaidYes or PartnerStep.Happened => PartnerStage.Helping,
            PartnerStep.Wrote or PartnerStep.FollowedUp or PartnerStep.Replied => PartnerStage.InTouch,
            _ => stage
        };

        return stage == PartnerStage.NotNow || reached > stage ? reached : stage;
    }

    /// <summary>
    /// The day an unanswered ask is given up on: a week after its follow-up,
    /// or the day after its event, whichever comes first. Null when neither
    /// is set, or when they have answered.
    /// </summary>
    public static DateOnly? ClosesOn(PartnerAsk ask)
    {
        if (ask.Status != EngagementStatus.Outreach) return null;

        var stop = ask.FollowedUpOn?.AddDays(FollowUpDays);
        var over = ask.ActivityOn?.AddDays(1);
        return stop is null || over < stop ? over : stop;
    }

    /// <summary>
    /// The last day a first message leaves time for the follow-up and a week
    /// to answer it before the event.
    /// </summary>
    public static DateOnly LastDayToAsk(DateOnly eventOn) => eventOn.AddDays(-(2 * FollowUpDays + 1));

    /// <summary>What one ask needs next.</summary>
    public static NextStep Next(PartnerAsk ask, bool knowWhereToWrite, DateOnly today)
    {
        switch (ask.Status)
        {
            case EngagementStatus.Draft:
                return knowWhereToWrite
                    ? new(NextKind.Ask, IsDue: false, Rung: ask.AskRung)
                    : new(NextKind.FindSomeone, Rung: ask.AskRung);

            case EngagementStatus.Outreach when ask.FollowedUpOn is not null:
                return new(NextKind.Close, ClosesOn(ask));

            case EngagementStatus.Outreach:
                var followUp = (ask.AskedOn ?? today).AddDays(FollowUpDays);
                // Nobody is chased about an event that is over, or that will be by then.
                return ask.ActivityOn is { } on && (followUp >= on || today > on)
                    ? new(NextKind.Close, ClosesOn(ask))
                    : new(NextKind.FollowUp, followUp, today >= followUp);

            case EngagementStatus.Scheduling or EngagementStatus.FollowUp when ask.TheirTurn:
                var nudge = (ask.FollowedUpOn ?? today).AddDays(FollowUpDays);
                return new(NextKind.FollowUp, nudge, today >= nudge);

            case EngagementStatus.Scheduling or EngagementStatus.FollowUp:
                return new(NextKind.Answer, ask.RepliedOn, IsDue: true);

            case EngagementStatus.Confirmed when ask.ActivityOn is { } day && day < today:
                return new(NextKind.MarkDone, day, IsDue: true);

            case EngagementStatus.Confirmed:
                return new(NextKind.MakeItHappen, ask.ActivityOn);

            default:
                return NextStep.None;
        }
    }

    /// <summary>
    /// What a partner needs next, over everything asked of them: what is due
    /// first, then whatever is open, then the rung after what they last did.
    /// </summary>
    public static NextStep Next(PartnerStage stage, IReadOnlyList<PartnerAsk> asks, bool knowWhereToWrite, DateOnly today)
    {
        var open = asks.Where(a => a.IsOpen).Select(a => Next(a, knowWhereToWrite, today)).ToList();
        if (open.Count > 0)
            return open.OrderByDescending(n => n.IsDue).ThenBy(n => n.On ?? DateOnly.MaxValue).First();

        if (stage == PartnerStage.NotNow) return NextStep.None;
        if (NextRung(asks) is { } rung && asks.Any(a => a.Status == EngagementStatus.Completed))
            return new(NextKind.AskForMore, Rung: rung);
        if (asks.Count > 0) return NextStep.None;

        return knowWhereToWrite
            ? new(NextKind.Ask, Rung: AskRung.Share)
            : new(NextKind.FindSomeone, Rung: AskRung.Share);
    }

    /// <summary>The rung above the highest they have said yes to, or the first. Null at the top of the ladder.</summary>
    public static AskRung? NextRung(IEnumerable<PartnerAsk> asks)
    {
        var yes = asks
            .Where(a => a.Status is EngagementStatus.Confirmed or EngagementStatus.Completed)
            .Select(a => (AskRung?)a.AskRung)
            .Max();

        return yes switch
        {
            null => AskRung.Share,
            AskRung.SharedAction => null,
            { } rung => rung + 1
        };
    }

    /// <summary>
    /// Whether there is somewhere to write: a person on file, or a channel
    /// that is more than "Website", which the tracker says when nobody has
    /// looked further.
    /// </summary>
    public static bool KnowWhereToWrite(int people, string? contactChannel) =>
        people > 0
        || (!string.IsNullOrWhiteSpace(contactChannel)
            && !string.Equals(contactChannel.Trim(), "Website", StringComparison.OrdinalIgnoreCase));

    /// <summary>How a message to them probably goes, guessed from how the tracker says to reach them.</summary>
    public static InteractionKind LikelyChannel(int peopleWithEmail, string? contactChannel)
    {
        var c = contactChannel?.ToLowerInvariant() ?? string.Empty;
        if (peopleWithEmail > 0 || c.Contains('@')) return InteractionKind.Email;
        if (c.Contains("form") || c.Contains("signup")) return InteractionKind.WebForm;
        if (c.Contains("meetup") || c.Contains("discord") || c.Contains("slack") || c.Contains("dm ")) return InteractionKind.Message;
        return InteractionKind.Email;
    }
}
