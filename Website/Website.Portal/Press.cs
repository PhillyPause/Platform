namespace Website.Portal;

/// <summary>
/// What the Press dialog offers a reporter, hand-edited like <see cref="Downloads"/>.
/// <c>Brand/Downloads/build.cs</c> makes every file in <c>wwwroot/press</c>, from
/// <c>Brand/Press</c> and the master logo.
/// </summary>
public static class Press
{
    /// <summary>Opens the front page with the dialog showing: the address on the press kit.</summary>
    public const string Path = "/press";

    /// <summary>Where the files are, under <c>wwwroot</c>.</summary>
    public const string Folder = "press/";

    /// <summary>Goes to Louis Berman, whose cell the number is. Both are on the papers in Brand/Press too.</summary>
    public const string Email = "press@phillypause.org";
    public const string Phone = "(215) 316-8538";
    public const string PhoneLink = "tel:+12153168538";

    /// <summary>To copy as it is, so it reads the way an American paper spells.</summary>
    public const string Boilerplate =
        "PhillyPause is an independent, volunteer-run organization in Philadelphia working to stop the race to build "
        + "superintelligent AI. It is asking for an international agreement, with China in it, to pause that work until it "
        + "can be shown to be safe, and for binding AI safety rules in Pennsylvania. More at phillypause.org.";

    public static readonly IReadOnlyList<Downloads.Group> Papers =
    [
        new("For January 30", [new("Media Advisory", "media-advisory.pdf", In: Folder)], Until: Rally.Ends),
        new("For any day", [new("Press Kit", "press-kit.pdf", In: Folder)])
    ];

    /// <summary>
    /// A picture to publish: what it is, the picture shown, and the files offered, each by its kind.
    /// <paramref name="OnNavy"/> is for one that would vanish on paper.
    /// </summary>
    public sealed record Picture(string Title, string Shown, IReadOnlyList<(string Kind, string Name)> Files, bool OnNavy = false, DateTimeOffset? Until = null);

    public static readonly IReadOnlyList<Picture> Pictures =
    [
        new("Logo", "phillypause-logo.svg", [("PNG", "phillypause-logo.png"), ("SVG", "phillypause-logo.svg")]),
        new("Logo in white", "phillypause-logo-white.svg", [("PNG", "phillypause-logo-white.png"), ("SVG", "phillypause-logo-white.svg")], OnNavy: true),
        new("Rally artwork", "regulate-ai-now.jpg", [("JPG", "regulate-ai-now.jpg")], Until: Rally.Ends)
    ];
}
