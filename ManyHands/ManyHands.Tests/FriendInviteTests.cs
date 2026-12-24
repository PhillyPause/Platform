using FluentAssertions;
using ManyHands.Core;

namespace ManyHands.Tests;

/// <summary>
/// The email someone sends a friend from their own mail: it names nobody it
/// should not, carries when and where, and its link can be counted.
/// </summary>
public sealed class FriendInviteTests
{
    private const string Url = "https://example.test/events/saturday-flyering";
    private const string When = "Saturday, August 22 at 10:00 AM (Eastern time)";
    private const string Where = "Clark Park";

    [Fact]
    public void It_says_what_when_and_where_and_links_with_the_friend_code()
    {
        var invite = FriendInvite.ToActivity("Saturday flyering", When, Where, Url);

        invite.Subject.Should().Be("Come with me: Saturday flyering");
        invite.Body.Should().Be(
            $"I signed up for Saturday flyering. Want to come with me?\n\n{When}\n{Where}\n\nSign up here:\n{Url}?src=friend");
    }

    [Fact]
    public void Work_with_no_time_or_place_leaves_no_gap() =>
        FriendInvite.ToActivity("Call your representative", null, " ", Url).Body
            .Should().Be($"I signed up for Call your representative. Want to come with me?\n\nSign up here:\n{Url}?src=friend");

    [Fact]
    public void A_title_that_ends_itself_gets_no_second_stop() =>
        FriendInvite.ToActivity("Regulate AI Now!!", When, Where, Url).Body
            .Should().StartWith("I signed up for Regulate AI Now!! Want to come with me?");

    /// <summary>No address in it: the reader picks who gets it, in their own mail app.</summary>
    [Fact]
    public void It_opens_the_readers_own_mail_with_the_address_left_blank()
    {
        var invite = FriendInvite.ToActivity("Tea & talk", When, Where, Url);

        invite.MailTo.Should().StartWith("mailto:?subject=Come%20with%20me%3A%20Tea%20%26%20talk&body=");
        Uri.UnescapeDataString(invite.MailTo.Split("&body=")[1]).ReplaceLineEndings("\n").Should().Be(invite.Body);
        invite.MailTo.Should().Contain("%0D%0A", "mail apps want both characters of a line break");
    }

    [Fact]
    public void Joining_has_one_too() =>
        FriendInvite.ToJoin("https://example.test/join").Body.Should().EndWith("https://example.test/join?src=friend");

    [Fact]
    public void Its_code_is_one_the_site_keeps() =>
        TrackingCode.Normalize(TrackingCode.Friend).Should().Be(TrackingCode.Friend);
}
