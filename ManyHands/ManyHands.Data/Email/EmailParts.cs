using System.Globalization;
using System.Net;
using System.Text;
using ManyHands.Core;

namespace ManyHands.Data.Email;

/// <summary>One piece of an email, as plain text and as HTML.</summary>
internal sealed record EmailPart(string Text, string Html);

/// <summary>
/// The pieces every email is made of, and the page around them: the logo, a
/// few short paragraphs, one big button. Tables and inline styles only,
/// because that is what Gmail, Outlook and Apple Mail render alike. Every
/// value is encoded here: a display name is whatever somebody typed.
/// </summary>
internal static class EmailParts
{
    private const string Ink = "#15110C";
    private const string Cream = "#FBF8F1";
    private const string Red = "#AE2012";
    private const string Rule = "#CFC7B6";
    private const string Muted = "#6A6254";
    private const string Navy = "#062F55";
    private const string PaleAmber = "#FFEDC6";
    private const string Sans = "Arial, Helvetica, sans-serif";
    private const string Serif = "Georgia, 'Times New Roman', serif";

    /// <summary>The PNG's own size is more than twice this, so it stays sharp on high-density screens.</summary>
    private const int LogoWidth = 120;
    private const int LogoHeight = 128;

    private const int CardWidth = 560;
    private const int TextWidth = 72;

    /// <summary>The page. Its parts are separated by a blank line in the text.</summary>
    /// <param name="preheader">What an inbox shows after the subject.</param>
    /// <param name="footer">Small print under the card, such as the way out.</param>
    public static EmailContent Compose(
        EmailSite site, string subject, string preheader, IEnumerable<EmailPart?> parts,
        EmailPart? footer = null, ActivityFeature? feature = null)
    {
        var shown = parts.OfType<EmailPart>().ToArray();
        var text = string.Join("\n\n", shown.Select(part => part.Text).Where(words => words.Length > 0));
        if (footer is not null) text += $"\n\n---\n{footer.Text}";

        return new EmailContent(
            subject, text, Page(site, subject, preheader, string.Concat(shown.Select(part => part.Html)), footer?.Html, feature));
    }

    private static string Page(
        EmailSite site, string subject, string preheader, string body, string? footer, ActivityFeature? feature)
    {
        var banner = feature is null
            ? string.Empty
            : $"""
              <tr><td style="padding:0;background-color:#FFA72D;">
              <a href="{E(site.Link(feature.Path))}" target="_blank" style="display:block;color:{Navy};text-decoration:none;"><img src="{E(site.Link(feature.BannerPath))}" width="{CardWidth}" alt="{E(feature.BannerAlt)}" style="display:block;border:0;outline:none;width:100%;max-width:{CardWidth}px;height:auto;font-family:{Sans};font-size:26px;font-weight:bold;line-height:1.3;text-align:center;color:{Navy};"></a>
              </td></tr>
              """;

        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="color-scheme" content="light">
            <meta name="supported-color-schemes" content="light">
            <title>{E(subject)}</title>
            </head>
            <body style="margin:0;padding:0;background-color:{Cream};">
            <div style="display:none;max-height:0;overflow:hidden;opacity:0;mso-hide:all;">{E(preheader)}</div>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="background-color:{Cream};">
            <tr><td align="center" style="padding:24px 12px 32px;">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="max-width:{CardWidth}px;background-color:#FFFFFF;border:1px solid {Rule};">
            {banner}
            <tr><td align="center" style="padding:28px 28px 0;">
            <a href="{E(site.Link("/"))}" target="_blank"><img src="{E(site.LogoUrl)}" width="{LogoWidth}" height="{LogoHeight}" alt="{E(Organisation.Name)}" style="display:block;border:0;outline:none;width:{LogoWidth}px;height:auto;"></a>
            </td></tr>
            <tr><td style="padding:24px 28px 16px;font-family:{Sans};font-size:16px;line-height:1.55;color:{Ink};">
            {body}
            </td></tr>
            </table>
            <div style="max-width:{CardWidth}px;margin:18px auto 0;font-family:{Sans};font-size:12px;line-height:1.6;color:{Muted};">
            {footer}
            <p style="margin:0;"><a href="{E(site.Link("/"))}" target="_blank" style="color:{Muted};">{E(Organisation.Name)}</a> &middot; Independent, volunteer-run, Philadelphia</p>
            </div>
            </td></tr>
            </table>
            </body>
            </html>
            """;
    }

    public static EmailPart Greeting(string displayName)
    {
        var text = $"Hi {PersonName.Proper(displayName)},";
        return new(text, $"""<p style="margin:0 0 14px;font-family:{Serif};font-size:24px;font-weight:bold;line-height:1.3;color:{Ink};">{E(text)}</p>""");
    }

    public static EmailPart Paragraph(string text) =>
        new(Wrap(text), $"""<p style="margin:0 0 16px;">{E(text)}</p>""");

    public static EmailPart Quiet(string text) =>
        new(Wrap(text), $"""<p style="margin:0 0 16px;font-size:14px;color:{Muted};">{E(text)}</p>""");

    /// <summary>Somebody's own words, set off as theirs, with their line breaks.</summary>
    public static EmailPart Quote(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        return new(
            string.Join('\n', lines),
            $"""<p style="margin:0 0 18px;padding:2px 0 2px 16px;border-left:3px solid {Red};">{string.Join("<br>", lines.Select(E))}</p>""");
    }

    /// <summary>
    /// The activity, with its day on a calendar leaf. The words in the text
    /// version line up; the title is in both.
    /// </summary>
    public static EmailPart Activity(EmailSite site, EmailActivity activity, string whenOngoing, bool addToCalendar = true)
    {
        var when = activity.StartsAt is DateTimeOffset s ? LocalTime.Format(s) : whenOngoing;
        var where = string.IsNullOrWhiteSpace(activity.Location) ? "To be confirmed" : activity.Location;
        var calendarUrl = addToCalendar && activity.StartsAt is not null
            ? site.Link(ManyHandsPaths.ActivityCalendar(activity.Slug))
            : null;

        var text = new StringBuilder($"What:  {activity.Title}\nWhen:  {when}\nWhere: {where}");
        if (!string.IsNullOrWhiteSpace(activity.MeetingUrl)) text.Append($"\nJoin online: {activity.MeetingUrl}");
        if (calendarUrl is not null) text.Append($"\nAdd it to your calendar: {calendarUrl}");

        var meeting = WebLink(activity.MeetingUrl) is { } url
            ? $"""<div style="margin-top:8px;"><a href="{E(url)}" target="_blank" style="color:{Red};font-weight:bold;">Join online</a></div>"""
            : string.Empty;
        var calendar = calendarUrl is null
            ? string.Empty
            : $"""<div style="margin-top:8px;"><a href="{E(calendarUrl)}" target="_blank" style="color:{Red};font-weight:bold;">Add it to your calendar</a></div>""";

        return new(text.ToString(),
            $"""
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin:4px 0 22px;background-color:{Cream};border:1px solid {Rule};">
            <tr>
            {CalendarLeaf(activity.StartsAt)}
            <td valign="top" style="padding:16px 18px;font-family:{Sans};font-size:15px;line-height:1.5;color:{Ink};">
            <div style="margin-bottom:4px;font-family:{Serif};font-size:20px;font-weight:bold;line-height:1.25;">{E(activity.Title)}</div>
            <div>{E(when)}</div>
            <div>{E(where)}</div>
            {meeting}{calendar}
            </td>
            </tr>
            </table>
            """);
    }

    private static string CalendarLeaf(DateTimeOffset? startsAt)
    {
        if (startsAt is not DateTimeOffset instant) return string.Empty;

        var day = LocalTime.ToLocal(instant);
        string Part(string format) => day.ToString(format, CultureInfo.InvariantCulture);

        return $"""
            <td valign="top" width="68" style="padding:16px 0 16px 18px;">
            <table role="presentation" width="68" cellpadding="0" cellspacing="0" border="0" style="border:1px solid {Navy};background-color:#FFFFFF;">
            <tr><td align="center" bgcolor="{Navy}" style="padding:4px 0;font-family:{Sans};font-size:12px;font-weight:bold;letter-spacing:1px;color:#FFFFFF;">{Part("MMM").ToUpperInvariant()}</td></tr>
            <tr><td align="center" style="padding:5px 0 0;font-family:{Sans};font-size:30px;font-weight:bold;line-height:1.1;color:{Navy};">{Part("%d")}</td></tr>
            <tr><td align="center" style="padding:0 0 5px;font-family:{Sans};font-size:12px;color:{Navy};">{Part("ddd")}</td></tr>
            </table>
            </td>
            """;
    }

    /// <summary>
    /// A short list under a heading: each line a link, and what there is to do
    /// about it. The text version puts the address under each.
    /// </summary>
    public static EmailPart List(string heading, IReadOnlyList<(string Name, string Url, string Words)> lines)
    {
        var rows = string.Concat(lines.Select(line =>
            $"""
            <tr><td style="padding:9px 0;border-top:1px solid {Rule};font-family:{Sans};font-size:15px;line-height:1.4;color:{Ink};">
            <a href="{E(line.Url)}" target="_blank" style="color:{Red};font-weight:bold;">{E(line.Name)}</a><br>{E(line.Words)}
            </td></tr>
            """));

        return new(
            $"{heading}\n\n{string.Join('\n', lines.Select(line => $"- {line.Name}: {line.Words}\n  {line.Url}"))}",
            $"""
            <p style="margin:8px 0 8px;font-family:{Serif};font-size:19px;font-weight:bold;line-height:1.3;">{E(heading)}</p>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin:0 0 20px;">
            {rows}
            </table>
            """);
    }

    /// <param name="lead">What the text version says just before the link, where there is no button to say it.</param>
    public static EmailPart Button(string label, string url, string lead) =>
        new($"{Wrap(lead)}\n\n{url}", ButtonHtml(label, url, Red, "8px auto 24px"));

    /// <summary>
    /// Drawn with borders, not padding: Outlook on Windows ignores padding on a
    /// link, so a padded button there shrinks to its words.
    /// </summary>
    private static string ButtonHtml(string label, string url, string color, string margin) =>
        $"""
        <table role="presentation" cellpadding="0" cellspacing="0" border="0" align="center" style="margin:{margin};">
        <tr><td align="center" bgcolor="{color}">
        <a href="{E(url)}" target="_blank" style="display:inline-block;background-color:{color};border-top:13px solid {color};border-bottom:13px solid {color};border-left:30px solid {color};border-right:30px solid {color};font-family:{Sans};font-size:17px;font-weight:bold;line-height:1.2;color:#FFFFFF;text-decoration:none;">{E(label)}</a>
        </td></tr>
        </table>
        """;

    /// <summary>
    /// "Send to a friend": in HTML a button that opens an email already
    /// written, in text the link to pass on.
    /// </summary>
    public static EmailPart Friend(FriendInvite invite, string url) =>
        new($"Bring a friend. Send them this link:\n{TrackingCode.Append(url, TrackingCode.Friend)}",
            $"""
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" border="0" style="margin:4px 0 22px;background-color:{PaleAmber};">
            <tr><td align="center" style="padding:18px 20px 20px;font-family:{Sans};font-size:15px;line-height:1.5;color:{Navy};">
            <div style="font-family:{Serif};font-size:20px;font-weight:bold;">Bring a friend</div>
            <div style="margin:4px 0 14px;">We have written the email. You pick who gets it.</div>
            {ButtonHtml("Send to a friend", invite.MailTo, Navy, "0 auto")}
            </td></tr>
            </table>
            """);

    /// <summary>A sentence with one link in it. The text version puts the address on a line of its own.</summary>
    public static EmailPart Linked(string before, string linkText, string url, string after = ".") =>
        new($"{Wrap($"{before}{linkText}{after}".TrimEnd('.', ' ') + ":")}\n{url}",
            $"""<p style="margin:0 0 16px;">{E(before)}<a href="{E(url)}" target="_blank" style="color:{Red};font-weight:bold;">{E(linkText)}</a>{E(after)}</p>""");

    /// <summary>The six digits, big enough to read across a desk, and in one piece so a double-click copies them all.</summary>
    public static EmailPart Code(string lead, string code) =>
        new($"{Wrap(lead)}\n\n{code}",
            $"""
            <p style="margin:0 0 8px;">{E(lead)}</p>
            <p style="margin:0 0 20px;font-family:Consolas, 'Courier New', monospace;font-size:32px;font-weight:bold;letter-spacing:4px;line-height:1.2;text-align:center;color:{Navy};">{E(code)}</p>
            """);

    /// <summary>The button's link written out, for a client that will not follow it. The text version has it already.</summary>
    public static EmailPart WrittenOut(string url) =>
        new(string.Empty,
            $"""
            <p style="margin:0 0 16px;font-size:13px;color:{Muted};">Button not working? Copy this link into your browser:<br>
            <a href="{E(url)}" target="_blank" style="color:{Muted};word-break:break-all;">{E(url)}</a></p>
            """);

    /// <summary>Small print with one link in it, under a rule.</summary>
    public static EmailPart Footnote(string before, string linkText, string url, string after) =>
        new($"{Wrap($"{before}{linkText}{after}".TrimEnd('.', ' ') + ":")}\n{url}",
            $"""
            <p style="margin:24px 0 12px;padding-top:16px;border-top:1px solid {Rule};font-size:13px;color:{Muted};">{E(before)}<a href="{E(url)}" target="_blank" style="color:{Muted};">{E(linkText)}</a>{E(after)}</p>
            """);

    /// <summary>The way out of email, in the small print under every message but the ones asked for.</summary>
    public static EmailPart WayOut(string unsubscribeUrl, string? why = null) =>
        new($"{(why is null ? string.Empty : Wrap(why) + "\n")}Stop receiving these emails: {unsubscribeUrl}",
            $"""<p style="margin:0 0 6px;">{(why is null ? string.Empty : E(why) + " ")}<a href="{E(unsubscribeUrl)}" target="_blank" style="color:{Muted};">Stop receiving these emails</a></p>""");

    /// <summary>
    /// An organizer typed it and it ends up in a link: anything but http or
    /// https is left as words.
    /// </summary>
    private static string? WebLink(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri.AbsoluteUri
            : null;

    /// <summary>Breaks a paragraph into lines short enough to read in any mail client.</summary>
    private static string Wrap(string text)
    {
        var wrapped = new StringBuilder(text.Length + 8);
        var column = 0;

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (column > 0 && column + 1 + word.Length > TextWidth)
            {
                wrapped.Append('\n');
                column = 0;
            }
            else if (column > 0)
            {
                wrapped.Append(' ');
                column++;
            }

            wrapped.Append(word);
            column += word.Length;
        }

        return wrapped.ToString();
    }

    /// <summary>Encodes text and attribute values alike; it covers the double quote too.</summary>
    private static string E(string text) => WebUtility.HtmlEncode(text);
}
