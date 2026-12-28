using ManyHands.Core;

namespace ManyHands.Tests;

/// <summary>The Outreach Kit's letters: one request each, what we know filled in, the rest left to the writer.</summary>
public sealed class PartnerLettersTests
{
    private const string Link = "https://example.test/?src=newsguild";

    private static readonly LetterEvent Rally = new("Regulate AI Now!!", "Saturday, January 30 at noon", "City Hall");

    private static LetterFacts Facts(LetterEvent? about = null, string? to = "jamie lee", string group = "Code for Philly (civic tech)") =>
        new(group, to, "Maya Okafor", about, Link);

    public static TheoryData<Audience, AskRung> EveryLetter()
    {
        var all = new TheoryData<Audience, AskRung>();
        foreach (var audience in Enum.GetValues<Audience>())
            foreach (var rung in Enum.GetValues<AskRung>())
                all.Add(audience, rung);
        return all;
    }

    [Theory]
    [MemberData(nameof(EveryLetter))]
    public void Every_letter_says_who_it_is_from_and_carries_their_link(Audience audience, AskRung rung)
    {
        foreach (var letter in new[]
                 {
                     PartnerLetters.First(audience, rung, Facts(Rally)), PartnerLetters.First(audience, rung, Facts()),
                     PartnerLetters.FollowUp("Hello", audience, rung, Facts(Rally)), PartnerLetters.FollowUp(null, audience, rung, Facts())
                 })
        {
            Assert.StartsWith("Hi Jamie,", letter.Body);
            Assert.EndsWith("Maya Okafor\nPhillyPause", letter.Body);
            Assert.Single(letter.Body.Split('\n'), line => line == Link);
            Assert.NotEmpty(letter.Subject);
            Assert.DoesNotContain("(civic tech)", letter.Subject + letter.Body);
            Assert.DoesNotContain("  ", letter.Body);
            Assert.DoesNotContain("..", letter.Body);
            Assert.DoesNotMatch("(?i)chapter|branch of|PauseAI US", letter.Body);
        }
    }

    [Theory]
    [InlineData(AskRung.Share)]
    [InlineData(AskRung.Table)]
    [InlineData(AskRung.CoHost)]
    [InlineData(AskRung.SharedAction)]
    public void A_letter_about_an_event_says_when_and_where(AskRung rung) =>
        Assert.Contains("Regulate AI Now!! (Saturday, January 30 at noon, City Hall).",
            PartnerLetters.First(Audience.Civic, rung, Facts(Rally)).Body);

    [Theory]
    [InlineData(null, Audience.Civic, "Hello,")]
    [InlineData("General address", Audience.Civic, "Hello,")]
    [InlineData("General address", Audience.Campus, "Hi Code for Philly team,")]
    [InlineData("Dr. Ada Park", Audience.Civic, "Hi Dr. Ada Park,")]
    public void The_greeting_is_a_persons_name_or_none(string? to, Audience audience, string greeting) =>
        Assert.StartsWith(greeting, PartnerLetters.First(audience, AskRung.Share, Facts(to: to)).Body);

    [Fact]
    public void The_follow_up_keeps_the_subject_of_the_first_message()
    {
        Assert.Equal("Re: Hello", PartnerLetters.FollowUp("Hello", Audience.Civic, AskRung.Share, Facts()).Subject);
        Assert.Equal("Re: Hello", PartnerLetters.FollowUp("Re: Hello", Audience.Civic, AskRung.Share, Facts()).Subject);
    }

    [Fact]
    public void Nothing_goes_with_a_bracket_still_to_fill_in()
    {
        var letter = PartnerLetters.First(Audience.Civic, AskRung.Share, Facts(Rally));

        Assert.Contains("[something specific", PartnerLetters.NotReady(letter.Subject, letter.Body));
        Assert.Contains("[Your message]", PartnerLetters.NotReady(PartnerLetters.Blank("Hello", Audience.Civic, Facts()).Body));
        Assert.Null(PartnerLetters.NotReady("Hello", "All of it written."));
    }

    [Fact]
    public void The_posts_name_the_next_event_and_leave_out_what_nobody_knows()
    {
        var withOne = PartnerLetters.Posts(Rally, Link);
        var withNone = PartnerLetters.Posts(null, Link);

        Assert.StartsWith("Regulate AI Now!!, Saturday, January 30 at noon, City Hall.", withOne[0].Title);
        Assert.Contains("[Event]", withNone[0].Title);
        Assert.All(withOne, post => Assert.Contains(Link, post.Body));
    }
}
