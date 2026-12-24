using ManyHands.Data;
using ManyHands.Data.Email;

namespace Website.Portal;

/// <summary>
/// The rally the front page leads with, hand-edited like its Next event box.
/// Everything that puts the rally first asks <see cref="IsAhead"/>, so the
/// banner and the phone bar come down by themselves when it
/// ends, and the video goes back to introducing itself.
/// </summary>
public static class Rally
{
    public const string Name = "Regulate AI Now!!";

    /// <summary>
    /// The published activity its registrations go to. Frozen since it was
    /// first published, so it keeps the rally's earlier name.
    /// </summary>
    public const string Slug = "philly-says-pause";

    /// <summary>The page that leads with it: where a friend signs up, and what its emails' picture opens.</summary>
    public const string Path = "/";

    /// <summary>
    /// What its emails carry (<see cref="EmailOptions.Features"/>): the banner,
    /// drawn for an email from <c>Brand/Email/rally.html</c>, and the guide.
    /// </summary>
    public static readonly ActivityFeature Email = new(
        BannerPath: "/img/email-rally.jpg",
        BannerAlt: "Regulate AI Now!! January 30, noon, City Hall",
        Path,
        GuideTitle: "Rally Day Guide",
        GuidePath: "/downloads/rally-day-guide.pdf");

    /// <summary>The element registering scrolls to.</summary>
    public const string Anchor = "rally-form";

    /// <summary>Saturday 30 January 2027, noon to 1:30 pm in Philadelphia.</summary>
    public static readonly DateTimeOffset Starts = new(2027, 1, 30, 12, 0, 0, TimeSpan.FromHours(-5));
    public static readonly DateTimeOffset Ends = new(2027, 1, 30, 13, 30, 0, TimeSpan.FromHours(-5));

    public static bool IsAhead(DateTimeOffset now) => now < Ends;

    /// <summary>Counted in Philadelphia's days, not in lots of 24 hours.</summary>
    public static string Countdown(DateTimeOffset now) =>
        (LocalTime.ToLocal(Starts).Date - LocalTime.ToLocal(now).Date).Days switch
        {
            <= 0 => "Today",
            1 => "Tomorrow",
            var days => $"{days} days to go"
        };
}
