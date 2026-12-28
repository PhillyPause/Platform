namespace ManyHands.Data.Email;

/// <summary>The <c>Email</c> configuration section.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>"log" (the default, which sends nothing) or "resend".</summary>
    public string Provider { get; set; } = "log";

    /// <summary>
    /// Must be on a dedicated mail subdomain with its own SPF, DKIM and DMARC,
    /// so app sending cannot damage the root domain's reputation.
    /// </summary>
    public string FromAddress { get; set; } = "volunteer@localhost";

    public string FromName { get; set; } = Core.Organisation.Name;

    public string? ReplyToAddress { get; set; }

    /// <summary>Resend API key. Never committed: user secrets locally, an env var in production.</summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// Where outreach mail — to offices, venues, partners — goes out from and
    /// replies come back to. Falls back to <see cref="FromAddress"/>.
    /// </summary>
    public string? OutreachAddress { get; set; }

    /// <summary>
    /// A Resend key that can read the mail it receives for
    /// <see cref="OutreachAddress"/>'s domain: one with full access, where
    /// <see cref="ApiKey"/> only sends. It is the switch. Without it nothing is
    /// fetched, and answers to outreach go to <see cref="ReplyToAddress"/>, so
    /// none are lost.
    /// </summary>
    public string? InboundApiKey { get; set; }

    public bool ReceivesMail => UsesResend && !string.IsNullOrWhiteSpace(InboundApiKey);

    /// <summary>The public origin every link in an email is built on.</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:5203";

    /// <summary>
    /// The activities whose emails carry a picture and something to read
    /// first, by slug. Set in code by the site, which holds the pictures.
    /// </summary>
    public Dictionary<string, ActivityFeature> Features { get; } = [];

    public bool UsesResend =>
        string.Equals(Provider, "resend", StringComparison.OrdinalIgnoreCase);
}
