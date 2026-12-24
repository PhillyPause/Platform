namespace ManyHands.Core;

/// <summary>
/// "Send to a friend": an email already written, for the reader to send from
/// their own mail app. Nothing goes from here, so a friend hears from someone
/// they know, nobody can use our address to write to a stranger, and we never
/// see who it went to. Its link carries <see cref="TrackingCode.Friend"/>, so
/// what friends bring in can be counted.
/// </summary>
public sealed record FriendInvite(string Subject, string Body)
{
    /// <summary>Opens the message in whatever the reader uses for mail, with the address left for them.</summary>
    public string MailTo =>
        $"mailto:?subject={Uri.EscapeDataString(Subject)}&body={Uri.EscapeDataString(Body.ReplaceLineEndings("\r\n"))}";

    /// <param name="url">Where the friend signs up, with no code on it yet.</param>
    public static FriendInvite ToActivity(string title, string? when, string? where, string url)
    {
        var details = string.Join('\n', new[] { when, where }.Where(line => !string.IsNullOrWhiteSpace(line)));

        return new(
            $"Come with me: {title}",
            $"""
             I signed up for {Sentence(title)} Want to come with me?

             {(details.Length > 0 ? details + "\n\n" : string.Empty)}Sign up here:
             {TrackingCode.Append(url, TrackingCode.Friend)}
             """.ReplaceLineEndings("\n"));
    }

    /// <param name="url">Where the friend joins, with no code on it yet.</param>
    public static FriendInvite ToJoin(string url) => new(
        $"Join {Organisation.Name} with me",
        $"""
         I joined {Organisation.Name}. They are volunteers in Philadelphia working to
         stop the race to build AI nobody can control. Want to join me?

         It takes a minute:
         {TrackingCode.Append(url, TrackingCode.Friend)}
         """.ReplaceLineEndings("\n"));

    /// <summary>A title ending a sentence: "Saturday flyering." but "Regulate AI Now!!", with no stop after it.</summary>
    public static string Sentence(string title) =>
        title.Length > 0 && title[^1] is '.' or '!' or '?' or '…' ? title : title + ".";
}
