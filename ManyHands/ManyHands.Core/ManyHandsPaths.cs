namespace ManyHands.Core;

/// <summary>
/// Every route ManyHands serves, in one place, so the links in an email and the
/// pages that answer them cannot drift apart. Volunteers' pages live under
/// <c>/volunteer</c>; the tools organizers use live under <c>/team</c>.
/// </summary>
public static class ManyHandsPaths
{
    /// <summary>Everything a volunteer has a page for sits under this.</summary>
    public const string Volunteer = "/volunteer";

    /// <summary>
    /// What is coming up, open to anyone: the front page's Events dialog, not
    /// a page of its own. <c>/events</c> loads the front page with it open.
    /// </summary>
    public const string Events = "/events";

    /// <summary>One activity and its signup form, at its readable address (<see cref="ActivitySlug"/>).</summary>
    public static string Activity(string slug) => $"{Events}/{slug}";

    /// <summary>One activity as a calendar file, for the link in its emails.</summary>
    public static string ActivityCalendar(string slug) => $"{Events}/{slug}/calendar.ics";

    /// <summary>
    /// Where activities lived before they had readable addresses. Emails and
    /// Discord posts already sent carry it, so it answers with a permanent
    /// redirect to <see cref="Activity"/>, for good.
    /// </summary>
    public const string LegacyActivity = "/volunteer/activity/{id:guid}";

    /// <summary>A volunteer's own signups and interests.</summary>
    public const string Me = "/volunteer/me";

    public const string SignIn = "/volunteer/sign-in";

    /// <summary>A page with one button: the organizers' app sends people here, as signing out must clear a cookie.</summary>
    public const string SignOut = "/volunteer/sign-out";

    /// <summary>
    /// Where a sign-in link lands. The page asks for one click before the token
    /// is spent, because mail scanners open links on the reader's behalf.
    /// </summary>
    public static string RedeemSignIn(string token) => $"/volunteer/sign-in/{token}";

    /// <summary>
    /// Joining is the front page's Join us dialog, not a page of its own:
    /// <c>/join</c> loads the front page with it open, and its form posts here.
    /// </summary>
    public const string Join = "/join";

    public static string AcceptInvite(string token) => $"/volunteer/join/{token}";

    /// <summary>
    /// The link in a joining email that says "this address is mine": the
    /// front page with a dialog whose button, not the visit, confirms, so a
    /// mail scanner cannot confirm anyone.
    /// </summary>
    public static string ConfirmJoin(string token) => $"/volunteer/confirm/{token}";

    /// <summary>
    /// Where confirming lands: the front page with the welcome open, after a
    /// redirect, so the account bar already shows them signed in.
    /// </summary>
    public const string Welcome = "/volunteer/welcome";

    /// <summary>
    /// Where joining lands: the front page with a dialog that says the
    /// email is on its way and what to look for. <c>?again=true</c> when it
    /// was sent again to someone who had not yet confirmed.
    /// </summary>
    public const string CheckEmail = "/volunteer/check-email";

    /// <summary>"Not you, or changed your mind?": asks, then deletes the person outright.</summary>
    public static string Remove(Guid commsKey) => $"/volunteer/remove/{commsKey}";

    /// <summary>The link in an email's footer: a page with a button, so a mail scanner cannot unsubscribe anyone.</summary>
    public static string Unsubscribe(Guid commsKey) => $"/volunteer/unsubscribe/{commsKey}";

    /// <summary>The List-Unsubscribe header's target: a mail client's own button POSTs here (RFC 8058).</summary>
    public static string OneClickUnsubscribe(Guid commsKey) => $"/volunteer/unsubscribe/{commsKey}/one-click";

    /// <summary>Where <c>/link</c> in Discord sends someone, to link that account to theirs.</summary>
    public static string LinkDiscord(string token) => $"/volunteer/link-discord/{token}";

    /// <summary>Everything held about the signed-in volunteer, as a file to keep.</summary>
    public const string Export = "/volunteer/me/export.json";

    /// <summary>Every published activity, for any calendar app.</summary>
    public const string Calendar = "/volunteer/calendar.ics";

    /// <summary>One volunteer's own signups. Unguessable rather than signed in.</summary>
    public static string PersonalCalendar(Guid calendarKey) => $"/volunteer/calendar/{calendarKey}.ics";

    /// <summary>The officials a volunteer has contacted from the action centre, and how.</summary>
    public const string MyOutreach = "/volunteer/outreach";

    /// <summary>A volunteer checking themselves in at the door, from the code an organizer shows.</summary>
    public static string SelfCheckIn(string token) => $"/volunteer/check-in/{token}";

    /// <summary>The organizers' console: every activity, drafts included.</summary>
    public const string Team = "/team";

    public const string TeamNewActivity = "/team/activity/new";

    /// <summary>One activity's roster, door list and publish switch.</summary>
    public static string TeamActivity(Guid activityId) => $"/team/activity/{activityId}";

    public static string TeamEditActivity(Guid activityId) => $"/team/activity/{activityId}/edit";

    /// <summary>The page to put on a screen at the door.</summary>
    public static string TeamCheckInCode(Guid activityId) => $"/team/activity/{activityId}/check-in";

    public const string TeamMembers = "/team/members";

    public const string TeamInvites = "/team/invites";

    /// <summary>The CRM: organizations, and the open tasks.</summary>
    public const string Crm = "/team/crm";

    public static string CrmOrganization(Guid organizationId) => $"/team/crm/organization/{organizationId}";

    public const string CrmPipeline = "/team/crm/pipeline";

    public static string CrmEngagement(Guid engagementId) => $"/team/crm/engagement/{engagementId}";

    public const string CrmOfficials = "/team/crm/officials";

    /// <summary>Who has contacted which officials from the action centre, and how.</summary>
    public const string TeamOutreach = "/team/outreach";

    /// <summary>The outreach log as a spreadsheet.</summary>
    public const string TeamOutreachCsv = "/team/outreach.csv";

    /// <summary>Partner outreach: every partner, where it stands, and what each has brought.</summary>
    public const string TeamPartners = "/team/partners";

    /// <summary>One event's asks, by where each stands. <c>?event=</c> takes the event's slug.</summary>
    public const string TeamPartnersBoard = "/team/partners/board";

    /// <summary>What <c>?whose=</c> on the board takes for partners nobody looks after.</summary>
    public const string BoardNobodys = "nobody";

    public static string TeamPartnersBoardFor(string eventSlug, string? whose = null) =>
        $"{TeamPartnersBoard}?event={Uri.EscapeDataString(eventSlug)}{(whose is null ? "" : $"&whose={whose}")}";

    /// <summary>One partner: whose they are, what is being asked of them, and what comes next.</summary>
    public static string TeamPartner(Guid organizationId) => $"{TeamPartners}/{organizationId}";

    /// <summary>The same page with one ask in hand.</summary>
    public static string TeamPartnerAsk(Guid organizationId, Guid askId) => $"{TeamPartner(organizationId)}?ask={askId}";

    /// <summary>
    /// Writing to a partner. <c>?ask=</c> names an ask there already is; for a
    /// new one, <c>?rung=</c> and <c>?event=</c> say what. <c>?to=</c> picks a
    /// person.
    /// </summary>
    public static string TeamPartnerWrite(Guid organizationId, Guid? askId = null, Guid? contactId = null, string? eventSlug = null)
    {
        var query = string.Join('&', new[]
        {
            askId is null ? null : $"ask={askId}",
            contactId is null ? null : $"to={contactId}",
            eventSlug is null ? null : $"event={Uri.EscapeDataString(eventSlug)}"
        }.OfType<string>());

        return $"{TeamPartner(organizationId)}/write{(query.Length == 0 ? string.Empty : $"?{query}")}";
    }

    /// <summary>The path a partner shares: the front page, with their code on it.</summary>
    public static string PartnerLink(string trackingCode) => TrackingCode.Append("/", trackingCode);

    /// <summary>Outreach mail, every thread.</summary>
    public const string Inbox = "/team/inbox";

    public static string InboxThread(Guid conversationId) => $"/team/inbox/{conversationId}";

    public const string InboxCompose = "/team/inbox/new";

    public const string InboxTemplates = "/team/inbox/templates";
}
