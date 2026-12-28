using ManyHands.Core;
using static ManyHands.Data.Email.EmailParts;

namespace ManyHands.Data.Email;

/// <summary>
/// Every email a volunteer gets from us, in our own words. Each goes out as
/// HTML, with the logo and one thing to press, and as plain text saying the
/// same (<see cref="EmailParts"/>). They are short: this is volunteers
/// organizing, not a marketing list.
/// </summary>
public static class EmailTemplates
{
    private const string Org = Organisation.Name;

    /// <summary>The joining email's subject, which the Check your email dialog quotes.</summary>
    public const string ConfirmJoinSubject = $"One click to finish joining {Org}";

    private const string ConfirmButton = "Confirm my email";

    /// <summary>
    /// A link and a code in one email: the link for whoever reads mail where
    /// they asked, the code for whoever asked from an installed app, which
    /// keeps its own cookies and so would not be signed in by the link.
    /// </summary>
    public static EmailContent MagicLink(
        EmailSite site, string displayName, string linkUrl, string code, TimeSpan validFor) =>
        Compose(site, $"Your {Org} sign-in link and code",
            preheader: $"Either one signs you in. They expire in {(int)validFor.TotalMinutes} minutes.",
            [
                Greeting(displayName),
                Button("Sign in", linkUrl, $"Here is your {Org} sign-in link:"),
                Code("Or type this code where you asked to sign in:", code),
                Quiet($"Either works once and expires in {(int)validFor.TotalMinutes} minutes. If you did not " +
                      "ask to sign in, ignore this email. Nothing has changed."),
                WrittenOut(linkUrl)
            ]);

    /// <param name="confirmUrl">
    /// Only for an address nobody has confirmed: signing up for one thing is
    /// not asking to hear about the rest, so this offers, once.
    /// </param>
    public static EmailContent SignupConfirmation(
        EmailSite site, string displayName, EmailActivity activity, bool waitlisted,
        string unsubscribeUrl, string? confirmUrl = null) =>
        // The subject is what an inbox shows: a waitlisted person must not
        // read "Signed up" there and turn up to a full room.
        Compose(site, waitlisted ? $"On the waitlist: {activity.Title}" : $"Signed up: {activity.Title}",
            preheader: waitlisted ? "If a place opens up, we will email you straight away." : "Here is when and where. Thank you for pitching in.",
            [
                Greeting(displayName),
                waitlisted
                    ? Paragraph($"You are on the waitlist for {FriendInvite.Sentence(activity.Title)} " +
                                "If a place opens up, we will email you straight away.")
                    : Paragraph($"You are signed up for {FriendInvite.Sentence(activity.Title)} Thank you for pitching in."),
                Activity(site, activity, "Ongoing. The organizers will be in touch about timing", addToCalendar: !waitlisted),
                waitlisted ? null : Guide(site, activity),
                // Nobody brings a friend to a full room.
                waitlisted ? null : BringAFriend(site, activity),
                confirmUrl is null
                    ? null
                    : Linked("Want to hear when something else like this comes up? One click ",
                        "confirms this address is yours", confirmUrl),
                Linked("Plans change. You can ", "see or cancel your signups", site.Link(ManyHandsPaths.Me))
            ],
            WayOut(unsubscribeUrl), activity.Feature);

    /// <summary>The email the public page promises: "we will email you if a place opens."</summary>
    public static EmailContent WaitlistPromoted(
        EmailSite site, string displayName, EmailActivity activity, string unsubscribeUrl) =>
        Compose(site, $"You are in: {activity.Title}",
            preheader: "A place opened up, and it is yours.",
            [
                Greeting(displayName),
                Paragraph($"A place opened up for {activity.Title}, and you are in."),
                Activity(site, activity, "See the activity page for timing"),
                Guide(site, activity),
                Linked("Can no longer make it? ", "Free the place for the next person", site.Link(ManyHandsPaths.Me))
            ],
            WayOut(unsubscribeUrl), activity.Feature);

    public static EmailContent ActivityReminder(
        EmailSite site, string displayName, EmailActivity activity, string unsubscribeUrl) =>
        Compose(site, $"Reminder: {activity.Title}",
            preheader: activity.StartsAt is DateTimeOffset s ? $"See you {LocalTime.FormatShort(s)}." : "See you there.",
            [
                Greeting(displayName),
                Paragraph($"A reminder that you are signed up for {FriendInvite.Sentence(activity.Title)}"),
                Activity(site, activity, "See the activity page for timing"),
                Guide(site, activity),
                BringAFriend(site, activity),
                Linked("Can no longer make it? ", "Let the organizers know by cancelling", site.Link(ManyHandsPaths.Me))
            ],
            WayOut(unsubscribeUrl), activity.Feature);

    /// <summary>
    /// Something new that matches what the volunteer said they like doing. One
    /// per activity per person, enforced by the ping claim.
    /// </summary>
    public static EmailContent InterestPing(
        EmailSite site, string displayName, EmailActivity activity, string unsubscribeUrl) =>
        Compose(site, $"New: {activity.Title}",
            preheader: "It matches what you said you like doing.",
            [
                Greeting(displayName),
                Paragraph("Something new matches what you said you like doing."),
                Activity(site, activity, "Ongoing. Help whenever you can", addToCalendar: false),
                Button("Have a look", site.Link(ManyHandsPaths.Activity(activity.Slug)), "Have a look, and sign up if you can:")
            ],
            WayOut(unsubscribeUrl, "You get these because of the interests you picked, which you can change from your page."),
            activity.Feature);

    /// <summary>
    /// An organizer asking somebody to join. It reads like a person wrote it,
    /// because one did: the note is theirs.
    /// </summary>
    public static EmailContent Invite(
        EmailSite site, string? invitedByName, string? note, string joinUrl, TimeSpan validFor)
    {
        var from = string.IsNullOrWhiteSpace(invitedByName)
            ? $"The organizers of {Org}"
            : $"{PersonName.Proper(invitedByName)}, from {Org},";

        return Compose(site, $"Join {Org}",
            preheader: $"{from} would like you to join us.",
            [
                Paragraph("Hello,"),
                Paragraph($"{from} would like you to join us."),
                string.IsNullOrWhiteSpace(note) ? null : Quote(note.Trim()),
                Paragraph($"{Org} is volunteers in Philadelphia working to stop the race to build AI nobody can " +
                          "control. You tell us what you are up for (tabling, calling Congress, events, writing) " +
                          "and we only tell you about those."),
                Button("Join us", joinUrl, "Join here:"),
                Quiet($"The link works once and expires in {(int)validFor.TotalDays} days. If this is not for you, " +
                      "ignore this email; we will not send another."),
                WrittenOut(joinUrl)
            ]);
    }

    /// <summary>
    /// The first thing someone receives when they join from the site. It asks
    /// one small thing and offers the way out just as plainly: volunteers owe
    /// us nothing, and someone else may have typed this address.
    /// </summary>
    public static EmailContent ConfirmJoin(
        EmailSite site, string displayName, string confirmUrl, string removeUrl, TimeSpan validFor) =>
        Compose(site, ConfirmJoinSubject,
            preheader: "One click and you are in. That is all we need.",
            [
                Greeting(displayName),
                Paragraph($"Thanks for joining {Org}. We are glad you are here."),
                Paragraph("One click tells us this address is really yours, and then you will hear from us when " +
                          "something comes up that matches what you ticked."),
                Button(ConfirmButton, confirmUrl, "Here is the link:"),
                Quiet("That is all. Until you click, this is the only email we send, apart from one reminder in " +
                      $"a few days. The link works for {(int)validFor.TotalDays} days."),
                WrittenOut(confirmUrl),
                Footnote("Not you, or changed your mind? ", "Remove my details", removeUrl, ", no questions asked.")
            ]);

    /// <summary>
    /// The one reminder for someone who has not confirmed. It says it is the
    /// last, and means it: doing nothing is a fine answer.
    /// </summary>
    public static EmailContent ConfirmNudge(
        EmailSite site, string displayName, string confirmUrl, string removeUrl) =>
        Compose(site, $"Still want to hear from {Org}?",
            preheader: "No rush and no pressure. One click, if you would still like to hear from us.",
            [
                Greeting(displayName),
                Paragraph($"A few days ago this address joined {Org}, and we have not heard back. No rush and no pressure."),
                Paragraph("If you would still like to hear when something matches what you ticked, one click does it."),
                Button(ConfirmButton, confirmUrl, "Here is the link:"),
                Quiet("If not, there is nothing to do. This is the last reminder we will send."),
                WrittenOut(confirmUrl),
                Footnote("Or ", "take your details off our list", removeUrl, " now.")
            ]);

    /// <summary>The first thing someone receives when they join: what is on, and where their page is.</summary>
    public static EmailContent Welcome(EmailSite site, string displayName, string unsubscribeUrl) =>
        Compose(site, $"Welcome to {Org}",
            preheader: "Glad to have you. Here is what is coming up.",
            [
                Greeting(displayName),
                Paragraph($"Welcome to {Org}. We are glad to have you. You told us what you like doing, and that is " +
                          "all we will email you about: new activities that match."),
                Button("See what is coming up", site.Link(ManyHandsPaths.Events), "See what is coming up:"),
                Friend(FriendInvite.ToJoin(site.Link(ManyHandsPaths.Join)), site.Link(ManyHandsPaths.Join)),
                Linked("Your signups and interests live on ", "your page", site.Link(ManyHandsPaths.Me), ", changeable any time.")
            ],
            WayOut(unsubscribeUrl));

    /// <summary>
    /// To an organizer: someone they wrote to has answered. It carries the
    /// answer, and a button rather than a reply address, because answering
    /// belongs in the thread where everyone can see it.
    /// </summary>
    public static EmailContent OutreachAnswered(EmailSite site, string displayName, OutreachNews news, string unsubscribeUrl)
    {
        var who = news.OrganizationName ?? OutreachEmail.SenderAddress(news.Email.FromAddress);
        var said = MailText.Split(news.Email.BodyText).Said;

        return Compose(site, $"{who} wrote back",
            preheader: news.Email.Subject,
            [
                Greeting(displayName),
                Paragraph($"{news.Email.FromAddress} answered “{news.Email.Subject}”:"),
                said.Length == 0 ? null : Quote(said.Length > LongestAnswer ? $"{said[..LongestAnswer].TrimEnd()}…" : said),
                Button("Answer them", site.Link(ManyHandsPaths.InboxThread(news.Email.ConversationId)), "Answer them here:"),
                Quiet("Write back from that page. A reply to this email comes to us, not to them.")
            ],
            WayOut(unsubscribeUrl));
    }

    /// <summary>To an organizer: a message of theirs bounced, so nobody is waiting to answer it.</summary>
    public static EmailContent OutreachUndelivered(EmailSite site, string displayName, OutreachNews news, string unsubscribeUrl) =>
        Compose(site, $"Not delivered: {news.Email.Subject}",
            preheader: $"It never reached {news.Email.ToAddress}.",
            [
                Greeting(displayName),
                Paragraph($"Your message “{news.Email.Subject}” never reached {news.Email.ToAddress}. The address may be wrong, or " +
                          "no longer used. Look for another, or another way to reach them, and try again."),
                Button("See the message", site.Link(ManyHandsPaths.InboxThread(news.Email.ConversationId)), "See the message:")
            ],
            WayOut(unsubscribeUrl));

    /// <summary>As much of an answer as the email about it carries; the thread has it all.</summary>
    private const int LongestAnswer = 1500;

    private static EmailPart BringAFriend(EmailSite site, EmailActivity activity)
    {
        var url = site.Link(activity.SignUpPath);
        return Friend(
            FriendInvite.ToActivity(
                activity.Title, activity.StartsAt is DateTimeOffset s ? LocalTime.Format(s) : null, activity.Location, url),
            url);
    }

    private static EmailPart? Guide(EmailSite site, EmailActivity activity) =>
        activity.Feature is { } feature
            ? Linked("Before you come, please read the ", feature.GuideTitle, site.Link(feature.GuidePath))
            : null;
}
