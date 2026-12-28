using System.Text.RegularExpressions;

namespace ManyHands.Core;

/// <summary>An event as a letter mentions it. The words for when are the caller's: "Saturday, January 30 at noon".</summary>
public sealed record LetterEvent(string Title, string? When, string? Where)
{
    /// <summary>"Regulate AI Now!!: Saturday, January 30 at noon, City Hall."</summary>
    internal string Line
    {
        get
        {
            var details = string.Join(", ", new[] { When, Where }.Where(part => !string.IsNullOrWhiteSpace(part)));
            return details.Length == 0 ? FriendInvite.Sentence(Title) : $"{Title}: {FriendInvite.Sentence(details)}";
        }
    }

    internal string Named => string.IsNullOrWhiteSpace(When) ? Title : $"{Title} ({When})";
}

/// <summary>What fills a letter in.</summary>
/// <param name="Group">The partner, as the list names them.</param>
/// <param name="To">Who it is to, or null when it is to nobody in particular.</param>
/// <param name="Writer">The organizer whose name it goes out under.</param>
/// <param name="Event">What it is about, if anything.</param>
/// <param name="Link">The partner's own link, with their code on it.</param>
public sealed record LetterFacts(string Group, string? To, string Writer, LetterEvent? Event, string Link);

public sealed record Letter(string Subject, string Body);

/// <summary>Something to post by hand where people already talk about this.</summary>
public sealed record KitPost(string Name, string Where, string? Title, string Body);

/// <summary>
/// The Outreach Kit's letters: five openings, one per <see cref="Audience"/>,
/// each followed by the one request the ask makes (<see cref="AskRung"/>), and
/// the single follow-up. What we know is filled in. What only the writer can
/// say stays in [square brackets], and nothing goes out while any are left
/// (<see cref="Unfilled"/>): a letter with nothing of theirs in it is a form
/// letter, and the kit sends none.
/// </summary>
public static partial class PartnerLetters
{
    private const string Org = Organisation.Name;

    private const string WhoWeAre =
        $"{Org}, an independent, volunteer-run Philadelphia group asking Congress to pause the race to build ever-more-powerful AI";

    /// <summary>The first message: who we are to them, one request, and their link.</summary>
    public static Letter First(Audience audience, AskRung rung, LetterFacts facts) => new(
        Subject(audience, rung, facts),
        Join(
            Greeting(audience, facts),
            Opening(audience, facts),
            Request(audience, rung, facts),
            Extra(audience, rung),
            facts.Link,
            SignOff(audience, facts)));

    /// <summary>The one follow-up, a week later: short, the same request, and a way to say no.</summary>
    /// <param name="subject">What the first message was called, when the site sent it.</param>
    public static Letter FollowUp(string? subject, Audience audience, AskRung rung, LetterFacts facts) => new(
        string.IsNullOrWhiteSpace(subject) ? $"Following up from {Org}" : Reply(subject),
        Join(
            Greeting(audience, facts),
            $"Following up once in case this got buried. The one ask: {ShortRequest(audience, rung, facts)}",
            "If now isn't a good time, no problem, and thanks for the work you do on [their issue].",
            facts.Link,
            SignOff(audience, facts)));

    /// <summary>For answering someone: the greeting and the name, and the middle left to write.</summary>
    public static Letter Blank(string? subject, Audience audience, LetterFacts facts) => new(
        string.IsNullOrWhiteSpace(subject) ? "[Subject]" : Reply(subject),
        Join(Greeting(audience, facts), "[Your message]", SignOff(audience, facts)));

    /// <summary>What is still in [square brackets], for the writer to fill in or take out.</summary>
    public static IReadOnlyList<string> Unfilled(params string?[] texts) =>
        [.. texts.SelectMany(text => Brackets().Matches(text ?? string.Empty).Select(m => m.Value)).Distinct(StringComparer.Ordinal)];

    /// <summary>Why a letter cannot go yet, or null when it can.</summary>
    public static string? NotReady(params string?[] texts) => Unfilled(texts) switch
    {
        [] => null,
        [var one] => $"Fill in or take out what is in brackets first: {one}",
        var several => $"Fill in or take out what is in brackets first: {string.Join(" and ", several)}"
    };

    /// <summary>"Re: " once, however many times the two of us have written.</summary>
    public static string Reply(string subject) =>
        subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase) ? subject : $"Re: {subject}";

    /// <summary>
    /// The kit's posts, for Reddit and anywhere else people talk in the open.
    /// They bring people to the site; nobody's name is collected there.
    /// </summary>
    public static IReadOnlyList<KitPost> Posts(LetterEvent? next, string link)
    {
        var what = next ?? new LetterEvent("[Event]", "[date]", "[venue]");
        return
        [
            new("An event", "r/philadelphia, r/philly",
                $"{what.Title}, {string.Join(", ", new[] { what.When, what.Where }.Where(p => !string.IsNullOrWhiteSpace(p)))}. " +
                "Open to anyone worried about where AI is going.",
                Join(
                    $"We're {Org}, a volunteer group of Philadelphians. Nobody pays us, and we answer to no national organization.",
                    $"Come to {FriendInvite.Sentence(what.Title)} No experience needed, and no sales pitch. If you've been reading " +
                    "AI headlines and wondering whether anyone local is doing anything, come say hi.",
                    $"RSVP: {link}")),
            new("Ask us anything", "r/philadelphia, once its moderators agree",
                "Our co-founder has lobbied Congress on AI risk more than 75 times. We're a Philly volunteer group. AMA.",
                Join(
                    $"We started {Org} because [one honest sentence on why].",
                    "Ask us anything: what we tell congressional offices, what a \"pause\" would actually mean, what's realistic, " +
                    "and where we might be wrong. We'll be here from [time] to [time].",
                    link)),
            new("A campus event", "r/upenn, r/Temple, r/Drexel, r/villanova",
                $"[Club] x {Org}: free AI screening and panel on [date], [room]",
                Join(
                    "A quick, free way to hear the AI-risk debate argued out loud, with time for questions.",
                    link)),
            new("A comment, where people are worried", "Threads about being anxious over AI", null,
                Join(
                    "If you'd like to do something with this worry rather than doomscroll, a few of us in Philly meet up and push " +
                    "our members of Congress on it. It's low commitment: one event, no obligation.",
                    link,
                    "Happy to answer questions here too."))
        ];
    }

    private static string Subject(Audience audience, AskRung rung, LetterFacts facts) => rung switch
    {
        AskRung.Table => "A table at one of your events?",
        AskRung.Speaker when audience is Audience.Civic => "A free community program on where AI is heading",
        AskRung.Speaker => $"A speaker on AI for {Name(facts)}?",
        AskRung.CoHost when audience is Audience.Campus => "Co-host a free AI screening or talk this semester?",
        AskRung.CoHost => "Co-host an event on AI with us?",
        AskRung.SharedAction => "One action together on AI?",
        _ => audience switch
        {
            Audience.AiRisk => "Philly AI-risk groups: can we cross-post events?",
            Audience.Labor => $"AI and [your members' work]: a Philly {(facts.Event is null ? "group" : "event")} your members may want",
            Audience.Campus => $"A Philly {(facts.Event is null ? "group" : "event")} on AI for your members",
            Audience.Civic => $"A Philadelphia {(facts.Event is null ? "group" : "event")} on where AI is heading",
            _ => "From phones to AI companions: Philly parents organizing"
        }
    };

    private static string Greeting(Audience audience, LetterFacts facts)
    {
        if (!string.IsNullOrWhiteSpace(facts.To) && facts.To != PartnerText.GeneralAddress)
        {
            // "Dr. Ada Park" is not "Hi Dr.,".
            var name = PersonName.Proper(facts.To);
            var first = name.Split(' ')[0];
            return $"Hi {(first.EndsWith('.') ? name : first)},";
        }

        return audience is Audience.Campus ? $"Hi {Name(facts)} team," : "Hello,";
    }

    private static string Opening(Audience audience, LetterFacts facts) => audience switch
    {
        Audience.AiRisk =>
            $"I'm {facts.Writer} with {WhoWeAre}. I found {Name(facts)} through [how, such as your meetups]. " +
            "Many of your members likely share our concern but have no local way to act on it.",
        Audience.Labor =>
            $"{Name(facts)} has been on the front line of AI at work: [something specific, such as an organizing drive or " +
            $"testimony at a hearing]. I'm {facts.Writer} with {WhoWeAre} until it can be made safe.",
        Audience.Campus =>
            $"I'm {facts.Writer} with {WhoWeAre}. We run free events on what AI could do and what to do about it, " +
            "with time for questions.",
        Audience.Civic =>
            $"I saw {Possessive(facts)} [something specific, such as a series, a dialogue or a statement]. I'm {facts.Writer} with {Org}, " +
            "an independent group of Philadelphia volunteers who give plain-language, nonpartisan talks on where AI development " +
            "is heading and what residents can do about it.",
        _ =>
            $"{Possessive(facts)} work on [phones and social media] is the closest thing we have to a playbook for AI. In March 2026 the " +
            "Pennsylvania Senate passed the SAFECHAT Act, on chatbots and kids, 49 to 1, and the House never voted on it. " +
            $"I'm {facts.Writer} with {Org}, an independent group of Philadelphia volunteers. We work on the bigger question: how " +
            "fast ever-more-powerful AI is being built."
    };

    private static string Request(Audience audience, AskRung rung, LetterFacts facts) => rung switch
    {
        AskRung.Share when facts.Event is { } e =>
            $"{NoEndorsement(audience)}Would you share our next event with {Members(audience)}? It's {e.Line}",
        AskRung.Share =>
            $"{NoEndorsement(audience)}Would you share our signup page with {Members(audience)}? People join by themselves, and " +
            "we write only to those who do.",

        AskRung.Table when facts.Event is { } e =>
            $"Could we set up a table at one of your events? We bring everything, and need only a corner. We'd be telling people about {e.Line}",
        AskRung.Table => "Could we set up a table at one of your events? We bring everything, and need only a corner.",

        AskRung.Speaker => audience switch
        {
            Audience.Labor =>
                "We aren't asking for an endorsement. Could we send a speaker to a membership or committee meeting? It's 15 minutes " +
                "plus questions, at no cost.",
            Audience.Civic =>
                "Could we offer a 45-minute talk with questions for the people you serve? We provide all the materials, and there's no fee.",
            Audience.Parents => "Could we join a meeting for a 15-minute briefing on AI companions and kids?",
            _ => "Could one of us speak at a meeting? It's 15 minutes plus questions, at no cost."
        },

        AskRung.CoHost when facts.Event is { } e =>
            $"Would you co-host our next event with us? It's {e.Line} Your name goes on it beside ours, and you help fill it.",
        AskRung.CoHost =>
            "Would you co-host a free screening of The AI Doc with us, followed by a panel and questions? We bring the film, the speakers and the " +
            "flyers. You bring a room and your members.",

        _ when facts.Event is { } e => $"Would {Name(facts)} stand with us? It's {e.Line} Bring your members and your own signs.",
        _ => "Would you join us in one shared action: a sign-on letter to Pennsylvania's members of Congress?"
    };

    private static string ShortRequest(Audience audience, AskRung rung, LetterFacts facts) => rung switch
    {
        AskRung.Share when facts.Event is { } e => $"could you share {e.Named} with {Members(audience)}?",
        AskRung.Share => $"could you share our signup link with {Members(audience)}?",
        AskRung.Table => "could we set up a table at one of your events?",
        AskRung.Speaker => "could one of us speak at a meeting of yours?",
        AskRung.CoHost when facts.Event is { } e => $"would you co-host {e.Named} with us?",
        AskRung.CoHost => "would you co-host a free screening and panel with us?",
        _ when facts.Event is { } e => $"would you stand with us at {e.Named}?",
        _ => "would you join us in a sign-on letter to Pennsylvania's members of Congress?"
    };

    /// <summary>What the kit adds after the request, for the groups it adds it for.</summary>
    private static string? Extra(Audience audience, AskRung rung) => (audience, rung) switch
    {
        (Audience.AiRisk, AskRung.Share) =>
            "We're glad to promote your events in return. Our co-founder has made the case to Congress more than 75 times, and " +
            "coming to one event commits nobody to anything more.",
        (Audience.Campus, AskRung.CoHost) => "If an event is too much right now, sharing our link with your members helps too.",
        _ => null
    };

    private static string NoEndorsement(Audience audience) =>
        audience is Audience.Labor ? "We aren't asking for an endorsement. " : string.Empty;

    private static string Members(Audience audience) => audience switch
    {
        Audience.AiRisk => "your list or Discord",
        Audience.Labor => "members who want to learn more",
        Audience.Civic => "the people you serve",
        Audience.Parents => "your families",
        _ => "your members"
    };

    private static string SignOff(Audience audience, LetterFacts facts) =>
        audience switch
        {
            Audience.Labor => "In solidarity,",
            Audience.Campus => "Best,",
            Audience.Civic => "Warmly,",
            Audience.Parents => "Thank you,",
            _ => "Thanks,"
        } + $"\n{facts.Writer}\n{Org}";

    /// <summary>"AI Safety Seeding Initiative", without the note to ourselves the list keeps in brackets.</summary>
    private static string Name(LetterFacts facts) => PartnerSheet.BareName(facts.Group);

    private static string Possessive(LetterFacts facts) =>
        Name(facts) is var name && name.EndsWith('s') ? $"{name}'" : $"{name}'s";

    private static string Join(params string?[] paragraphs) =>
        string.Join("\n\n", paragraphs.Where(p => !string.IsNullOrWhiteSpace(p)));

    [GeneratedRegex(@"\[[^\[\]\r\n]{1,300}\]")]
    private static partial Regex Brackets();
}
