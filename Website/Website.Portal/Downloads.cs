namespace Website.Portal;

/// <summary>
/// What the Downloads dialog offers, hand-edited like <see cref="Rally"/>. To
/// add something: put the PDF in <c>wwwroot/downloads</c>, or have
/// <c>Brand/Downloads/build.cs</c> print it there, and list it in a group
/// here. Keep it to the few things that do the most good, one PDF each: a
/// title is all the reader sees, so it has to say what the thing is, in few
/// enough words to fit one line on a phone.
/// </summary>
public static class Downloads
{
    /// <summary>Opens the front page with the dialog showing: the address to share.</summary>
    public const string Path = "/downloads";

    /// <summary>Where the files are, under <c>wwwroot</c>.</summary>
    public const string Folder = "downloads/";

    /// <summary>
    /// One thing to download: its title, and its file's name in <c>wwwroot/downloads</c>.
    /// <paramref name="Flag"/> is for the one thing nobody should miss: it follows the
    /// title in red, and sets the pair in bold capitals. <paramref name="In"/> is its folder:
    /// the Press dialog's papers (<see cref="Press"/>) have one of their own.
    /// </summary>
    public sealed record Item(string Title, string Name, string? Flag = null, string In = Folder)
    {
        public string Href => In + Name;
    }

    /// <summary>
    /// Things that belong together. A <paramref name="Note"/> goes at the foot of the dialog, and
    /// with <paramref name="Until"/> the group and its note come down by themselves then.
    /// </summary>
    public sealed record Group(string Title, IReadOnlyList<Item> Items, string? Note = null, DateTimeOffset? Until = null);

    public static readonly IReadOnlyList<Group> All =
    [
        new("For January 30",
            [
                new("Rally Day Guide", "rally-day-guide.pdf", "Must read!"),
                new("PA Politician Briefing", "pa-politician-briefing.pdf"),
                new("Flyer: Out of Control", "regulate-ai-now-out-of-control.pdf"),
                new("Flyer: Hardworking Philadelphians", "regulate-ai-now-jobs.pdf"),
                new("Flyer: Protect Our Kids", "regulate-ai-now-kids.pdf"),
                new("Flyer: Make Data Centers Pay", "regulate-ai-now-data-centers.pdf")
            ],
            "Post flyers where you have permission, never on poles, mailboxes or cars.",
            Rally.Ends),
        new("For any day",
            [
                new("Sign Ideas", "sign-ideas.pdf"),
                new("Incidents Card", "incidents-card.pdf"),
                new("Incidents Card, With Quotes", "incidents-card-quotes.pdf"),
                new("What to Say About AI", "what-to-say.pdf"),
                new("Position Paper: Pause the Race", "position-pause.pdf"),
                new("One-Page Ask for Officials", "one-page-brief.pdf")
            ])
    ];

    public static IReadOnlyList<Group> Available(DateTimeOffset now) => Available(All, now);

    public static IReadOnlyList<Group> Available(IReadOnlyList<Group> groups, DateTimeOffset now) =>
        [.. groups.Where(group => group.Until is not DateTimeOffset until || now < until)];
}
