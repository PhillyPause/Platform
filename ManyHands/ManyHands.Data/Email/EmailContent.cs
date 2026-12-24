using ManyHands.Core;

namespace ManyHands.Data.Email;

/// <summary>
/// One email, both ways: the plain text and the HTML, sent together so the
/// reader's mail client shows whichever it can. Both are made from the same
/// parts (<see cref="EmailParts"/>), so they cannot say different things.
/// </summary>
public sealed record EmailContent(string Subject, string Body, string Html);

/// <summary>The site an email points back to. Every link in one is absolute.</summary>
public sealed record EmailSite(string BaseUrl)
{
    /// <summary>The logo, on the site: mail clients do not draw SVG, so it is a PNG.</summary>
    public const string LogoPath = "/img/email-logo.png";

    public string LogoUrl => Link(LogoPath);

    public string Link(string path) => $"{BaseUrl.TrimEnd('/')}{path}";
}

/// <summary>What an email says about the activity it is about.</summary>
public sealed record EmailActivity(
    string Title, string Slug, DateTimeOffset? StartsAt, string? Location,
    string? MeetingUrl = null, ActivityFeature? Feature = null)
{
    /// <summary>Where a friend signs up: the page that leads with it, or its own.</summary>
    public string SignUpPath => Feature?.Path ?? ManyHandsPaths.Activity(Slug);
}

/// <summary>
/// The extra an activity worth it gets in its emails: a picture across the
/// top, and the one thing to read before coming. Keyed by the activity's slug
/// in <see cref="EmailOptions.Features"/>.
/// </summary>
/// <param name="BannerPath">The picture, on the site: a JPEG or PNG, since Outlook draws no WebP.</param>
/// <param name="BannerAlt">Its words, for a client that shows no pictures until asked.</param>
/// <param name="Path">The page that leads with the activity, which the picture and a friend's link open.</param>
public sealed record ActivityFeature(
    string BannerPath, string BannerAlt, string Path, string GuideTitle, string GuidePath);
