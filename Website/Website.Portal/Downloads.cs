namespace Website.Portal;

/// <summary>
/// What the Downloads dialog offers, hand-edited like <see cref="Rally"/>. To
/// add something: put the file in <c>wwwroot/downloads</c>, with a picture of
/// it, and add it to a group here, or start a new group.
/// </summary>
public static class Downloads
{
    /// <summary>Opens the front page with the dialog showing: the address to share.</summary>
    public const string Path = "/downloads";

    private const string Folder = "downloads/";

    /// <summary>One file: what its button says, and its name in <c>wwwroot/downloads</c>.</summary>
    public sealed record File(string Label, string Name)
    {
        public string Href => Folder + Name;

        public string Kind => System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();
    }

    /// <summary>One thing to download, in each version it comes in.</summary>
    public sealed record Item(string Title, string About, string Picture, IReadOnlyList<File> Files)
    {
        public string PictureHref => Folder + Picture;
    }

    /// <summary>Things that belong together. With <paramref name="Until"/>, it comes down by itself then.</summary>
    public sealed record Group(string Title, string Note, IReadOnlyList<Item> Items, DateTimeOffset? Until = null);

    public static readonly IReadOnlyList<Group> All =
    [
        new("Rally flyers",
            "Letter size, one side. Print a few, post them, hand them out. Grayscale is made for the office copier.",
            [
                Flyer("Out of control", "The one for anybody: our jobs, our families, our community.", "out-of-control"),
                Flyer("Hardworking Philadelphians", "For workplaces, break rooms and union halls.", "jobs"),
                Flyer("Protect our kids", "For parents, schools and congregations.", "kids"),
                Flyer("Make data centers pay their share", "Electric bills and water, for anybody who pays for either.", "data-centers")
            ],
            Rally.Ends)
    ];

    public static IReadOnlyList<Group> Available(DateTimeOffset now) =>
        [.. All.Where(group => group.Until is not DateTimeOffset until || now < until)];

    private static Item Flyer(string title, string about, string name) =>
        new(title, about, $"regulate-ai-now-{name}.webp",
        [
            new("Color", $"regulate-ai-now-{name}.pdf"),
            new("Grayscale", $"regulate-ai-now-{name}-grayscale.pdf")
        ]);
}
