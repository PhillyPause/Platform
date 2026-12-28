using System.Net;
using System.Text.RegularExpressions;

namespace ManyHands.Core;

/// <summary>A message's own words, and the earlier mail copied underneath them, if any.</summary>
public sealed record MailBody(string Said, string? Quoted);

/// <summary>Reading mail other people's programs wrote.</summary>
public static partial class MailText
{
    /// <summary>
    /// The words of a message that came as HTML alone. Nothing of the HTML
    /// survives, so none of it can run or load anything on our pages.
    /// </summary>
    public static string FromHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;

        var text = Unseen().Replace(html, string.Empty);
        text = Whitespace().Replace(text, " ");
        text = ParagraphEnd().Replace(text, "\n\n");
        text = LineEnd().Replace(text, "\n");
        text = Tag().Replace(text, string.Empty);
        text = WebUtility.HtmlDecode(text).Replace('\u00A0', ' ');

        return Tidy(text);
    }

    /// <summary>
    /// Splits off the conversation so far, which mail programs copy under every
    /// answer. A message that is all quotation, or answers in between the
    /// lines of one, is left whole.
    /// </summary>
    public static MailBody Split(string? text)
    {
        var whole = Tidy((text ?? string.Empty).ReplaceLineEndings("\n"));

        var at = new[] { OnSomeoneWrote(), OriginalMessage(), OutlookHeader(), QuotedToTheEnd() }
            .Select(start => start.Match(whole))
            .Where(match => match.Success)
            .Select(match => match.Index)
            .DefaultIfEmpty(-1)
            .Min();

        var said = at > 0 ? whole[..at].TrimEnd() : string.Empty;
        return said.Length == 0 ? new(whole, null) : new(said, whole[at..].Trim());
    }

    private static string Tidy(string text) =>
        BlankLines().Replace(TrailingSpace().Replace(text, "\n"), "\n\n").Trim();

    [GeneratedRegex(@"<(script|style|head|title)\b.*?</\1\s*>|<!--.*?-->", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Unseen();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"</(p|h[1-6]|blockquote|table|ul|ol)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex ParagraphEnd();

    [GeneratedRegex(@"<br\b[^>]*>|</(div|li|tr)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineEnd();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"[ \t]+\n")]
    private static partial Regex TrailingSpace();

    [GeneratedRegex(@"\n[ \t]*(\n[ \t]*)+")]
    private static partial Regex BlankLines();

    /// <summary>"On Mon, Jan 4, 2027 at 9:12 AM Louis Berman wrote:", which many programs wrap onto a second line.</summary>
    [GeneratedRegex(@"^On [^\n]{4,250}(\n[^\n]{0,250}){0,2}? wrote:[ \t]*$", RegexOptions.Multiline)]
    private static partial Regex OnSomeoneWrote();

    [GeneratedRegex(@"^-{2,}\s*Original Message\s*-{2,}", RegexOptions.Multiline | RegexOptions.IgnoreCase)]
    private static partial Regex OriginalMessage();

    [GeneratedRegex(@"^(_{10,}\n+)?From: [^\n]+\n(Sent|Date): ", RegexOptions.Multiline)]
    private static partial Regex OutlookHeader();

    [GeneratedRegex(@"^>[^\n]*(\n(>[^\n]*|[ \t]*))*\z", RegexOptions.Multiline)]
    private static partial Regex QuotedToTheEnd();
}
