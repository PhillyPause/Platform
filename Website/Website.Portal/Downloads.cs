namespace Website.Portal;

/// <summary>
/// What the Downloads dialog offers, hand-edited like <see cref="Rally"/>. To
/// add something: put the file in <c>wwwroot/downloads</c>, or have
/// <c>Brand/Downloads/build.cs</c> print it there, and list it in a group
/// here. Titles have to say what a thing is: nothing else describes it.
/// </summary>
public static class Downloads
{
    /// <summary>Opens the front page with the dialog showing: the address to share.</summary>
    public const string Path = "/downloads";

    /// <summary>Where the files are, under <c>wwwroot</c>.</summary>
    public const string Folder = "downloads/";

    /// <summary>One file: what its link says, and its name in <c>wwwroot/downloads</c>.</summary>
    public sealed record File(string Label, string Name)
    {
        public string Href => Folder + Name;

        public string Kind => System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
    }

    /// <summary>One thing to download, in each version it comes in.</summary>
    public sealed record Item(string Title, IReadOnlyList<File> Files);

    /// <summary>Things that belong together. With <paramref name="Until"/>, it comes down by itself then.</summary>
    public sealed record Group(string Title, string Note, IReadOnlyList<Item> Items, DateTimeOffset? Until = null);

    public static readonly IReadOnlyList<Group> All =
    [
        new("For January 30",
            "The flyers are letter size, to post or hand out. Grayscale is made for the office copier.",
            [
                Paper("Rally day guide: getting there, what to bring", "rally-day-guide", pages: 1),
                Paper("Invite your group: words to copy and send", "invite-your-group", pages: 1),
                Flyer("Flyer: Out of control, for anybody", "out-of-control"),
                Flyer("Flyer: Hardworking Philadelphians", "jobs"),
                Flyer("Flyer: Protect our kids", "kids"),
                Flyer("Flyer: Make data centers pay their share", "data-centers")
            ],
            Rally.Ends),
        new("Signs to carry",
            "The poster is 18 by 24 inches, for a copy shop, and shrinks to 11 by 17. The home version prints on four letter sheets that tape together.",
            [
                Sign("Regulate AI Now!!", "regulate-ai-now"),
                Sign("Philly says pause", "philly-says-pause"),
                Sign("Stop the AI death race", "stop-the-race"),
                Sign("We the people say pause", "we-the-people"),
                Sign("Keep humans in charge", "humans-in-charge"),
                Sign("Prove it’s safe first", "prove-its-safe"),
                Sign("AI needs laws, not promises", "laws-not-promises"),
                Sign("72% say AI is moving too fast", "too-fast"),
                Sign("Protect Philly jobs", "jobs"),
                Sign("Protect our kids", "kids"),
                Sign("Data centers: pay your share", "data-centers"),
                Sign("Harrisburg: pass an AI safety law", "harrisburg"),
                Sign("I’m here because… (write your own)", "here-because"),
                Sign("Kids say pause (color it in)", "color-in")
            ]),
        new("Quick guides",
            "Read one on the way, or print it for a friend.",
            [
                Paper("What to say about AI, and to hard questions", "what-to-say", pages: 2),
                Paper("Know your rights at a protest in Pennsylvania", "know-your-rights", pages: 1),
                Paper("Make your own sign", "make-a-sign", pages: 1),
                Paper("Chants for the rally", "rally-chants", pages: 1),
                Paper("Hand out flyers, and where you may", "hand-out-flyers", pages: 1),
                Paper("Call, write or visit your officials", "contact-your-officials", pages: 1)
            ]),
        new("Position papers",
            "What we want and why, with sources. Two pages each.",
            [
                Paper("Pause the race to superintelligence", "position-pause", pages: 2),
                Paper("A safety law for Pennsylvania", "position-pennsylvania", pages: 2),
                Paper("Protect Philadelphia’s jobs", "position-jobs", pages: 2),
                Paper("Protect our kids", "position-kids", pages: 2),
                Paper("Make data centers pay their share", "position-data-centers", pages: 2)
            ]),
        new("Fact sheets",
            "Our main figures, and where they come from.",
            [
                Paper("AI in numbers: the facts, with sources", "facts-with-sources", pages: 2),
                Paper("The week AI agents broke out: Hugging Face, July 2026", "ai-agents-break-in", pages: 1)
            ]),
        new("For your elected officials",
            "The brief is to leave behind after a meeting. Print postcards on card stock, both sides, and cut each sheet into four.",
            [
                Paper("One-page brief: what we’re asking you to do", "one-page-brief", pages: 1),
                Paper("Postcards to Congress: Pause the AI race", "postcards-congress", pages: 2),
                Paper("Postcards to Harrisburg: Pass an AI safety law", "postcards-harrisburg", pages: 2)
            ])
    ];

    public static IReadOnlyList<Group> Available(DateTimeOffset now) =>
        [.. All.Where(group => group.Until is not DateTimeOffset until || now < until)];

    private static Item Paper(string title, string name, int pages) =>
        new(title, [new(pages is 1 ? "1 page" : $"{pages} pages", $"{name}.pdf")]);

    private static Item Sign(string title, string name) =>
        new(title, [new("Poster", $"sign-{name}.pdf"), new("Home", $"sign-{name}-home.pdf")]);

    private static Item Flyer(string title, string name) =>
        new(title,
        [
            new("Color", $"regulate-ai-now-{name}.pdf"),
            new("Grayscale", $"regulate-ai-now-{name}-grayscale.pdf")
        ]);
}
