using ManyHands.Core;

namespace ManyHands.Tests;

/// <summary>Reading mail other people's programs wrote.</summary>
public sealed class MailTextTests
{
    [Theory]
    [InlineData("<p>Hello,</p><p>Yes &amp; thanks.</p>", "Hello,\n\nYes & thanks.")]
    [InlineData("<div>One<br>two</div><div>three</div>", "One\ntwo\nthree")]
    [InlineData("<style>p { color: red }</style><script>alert(1)</script><p>Only this</p>", "Only this")]
    [InlineData("<p>&lt;script&gt;alert(1)&lt;/script&gt;</p>", "<script>alert(1)</script>")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void Html_becomes_its_words(string? html, string expected) => Assert.Equal(expected, MailText.FromHtml(html));

    [Theory]
    [InlineData("Yes!\n\nOn Mon, Jan 4, 2027 at 9:12 AM Maya Okafor <a@example.test> wrote:\n> Hello", "Yes!")]
    [InlineData("Yes!\r\n\r\nOn Mon, Jan 4, 2027 at 9:12 AM Maya Okafor at PhillyPause\r\n<a@example.test> wrote:\r\n\r\n> Hello", "Yes!")]
    [InlineData("Yes!\n\n-----Original Message-----\nFrom: Maya", "Yes!")]
    [InlineData("Yes!\n\n________________________________\nFrom: Maya Okafor <a@example.test>\nSent: Monday\nTo: Us\nSubject: Hello\n\nHi", "Yes!")]
    [InlineData("Yes!\n\n> Hello\n>\n> Hi", "Yes!")]
    public void The_mail_copied_underneath_is_set_apart(string text, string said)
    {
        var body = MailText.Split(text);

        Assert.Equal(said, body.Said);
        Assert.NotNull(body.Quoted);
    }

    [Theory]
    [InlineData("On Monday we meet. Our chair wrote: come along.")]
    [InlineData("> Could you share it?\nYes.\n> And bring people?\nSome.")]
    [InlineData("On Mon, Jan 4, 2027 at 9:12 AM Maya wrote:\n> Hello")]
    public void A_message_with_nothing_of_its_own_to_set_apart_stays_whole(string text)
    {
        var body = MailText.Split(text);

        Assert.Equal(text, body.Said);
        Assert.Null(body.Quoted);
    }
}
