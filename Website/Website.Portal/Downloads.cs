namespace Website.Portal;

/// <summary>
/// What the Downloads dialog offers, hand-edited like <see cref="Rally"/>. To
/// add something: put the PDF in <c>wwwroot/downloads</c>, or have
/// <c>Brand/Downloads/build.cs</c> print it there, and list it in a group
/// here. Keep it to the few things that do the most good, one PDF each: a
/// title is all the reader sees, so it has to say what the thing is.
/// </summary>
public static class Downloads
{
    /// <summary>Opens the front page with the dialog showing: the address to share.</summary>
    public const string Path = "/downloads";

    /// <summary>Where the files are, under <c>wwwroot</c>.</summary>
    public const string Folder = "downloads/";

    /// <summary>One thing to download: its title, and its file's name in <c>wwwroot/downloads</c>.</summary>
    public sealed record Item(string Title, string Name)
    {
        public string Href => Folder + Name;
    }

    /// <summary>Things that belong together. With <paramref name="Until"/>, it comes down by itself then.</summary>
    public sealed record Group(string Title, IReadOnlyList<Item> Items, string? Note = null, DateTimeOffset? Until = null);

    public static readonly IReadOnlyList<Group> All =
    [
        new("For January 30",
            [
                new("Rally day guide", "rally-day-guide.pdf"),
                new("Flyer: Out of control", "regulate-ai-now-out-of-control.pdf"),
                new("Flyer: Hardworking Philadelphians", "regulate-ai-now-jobs.pdf"),
                new("Flyer: Protect our kids", "regulate-ai-now-kids.pdf"),
                new("Flyer: Make data centers pay their share", "regulate-ai-now-data-centers.pdf")
            ],
            "Post flyers where you have permission, never on poles, mailboxes or cars.",
            Rally.Ends),
        new("For any day",
            [
                new("Sign Ideas", "sign-ideas.pdf"),
                new("Incidents card: six months of AI gone wrong", "incidents-card.pdf"),
                new("Incidents card, with quotes on the back", "incidents-card-quotes.pdf"),
                new("What to say about AI", "what-to-say.pdf"),
                new("Position paper: Pause the race to superintelligence", "position-pause.pdf"),
                new("One-page brief for your elected officials", "one-page-brief.pdf")
            ])
    ];

    public static IReadOnlyList<Group> Available(DateTimeOffset now) =>
        [.. All.Where(group => group.Until is not DateTimeOffset until || now < until)];
}
