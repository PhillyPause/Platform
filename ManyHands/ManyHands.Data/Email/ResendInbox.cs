using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ManyHands.Core;

namespace ManyHands.Data.Email;

/// <summary>A message we sent that never arrived, and what the provider calls it.</summary>
public sealed record UndeliveredEmail(string ProviderId, string Event);

/// <summary>
/// The other half of the provider: the mail it has received for us, and what
/// became of the mail we sent. Reading either takes a key with full access,
/// so it is its own key (<see cref="EmailOptions.InboundApiKey"/>) and the
/// one that sends can stay a key that only sends.
/// </summary>
public sealed class ResendInbox(HttpClient http)
{
    /// <summary>The most the provider hands over at once.</summary>
    internal const int PageSize = 100;

    /// <summary>What it calls a message that will not arrive. A delay is not one: it is still trying.</summary>
    private static readonly string[] Lost = ["bounced", "failed", "suppressed"];

    /// <summary>The ids of what has come in, newest first, and whether there is more after them.</summary>
    public async Task<(IReadOnlyList<string> Ids, bool More)> ListReceivedAsync(string? after, CancellationToken ct = default)
    {
        var page = await http.GetFromJsonAsync<Page>(
            $"emails/receiving?limit={PageSize}{(after is null ? string.Empty : $"&after={Uri.EscapeDataString(after)}")}", ct);
        return ([.. page?.Data?.Select(e => e.Id).OfType<string>() ?? []], page?.HasMore ?? false);
    }

    /// <summary>One received message, whole. Null when it has gone since it was listed.</summary>
    public async Task<InboundEmail?> GetReceivedAsync(string id, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"emails/receiving/{Uri.EscapeDataString(id)}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();

        var mail = await response.Content.ReadFromJsonAsync<Received>(ct);
        return mail is null ? null : Read(id, mail);
    }

    /// <summary>Which of the latest messages we sent will not arrive.</summary>
    public async Task<IReadOnlyList<UndeliveredEmail>> ListUndeliveredAsync(CancellationToken ct = default)
    {
        var page = await http.GetFromJsonAsync<Page>($"emails?limit={PageSize}", ct);
        return
        [
            .. page?.Data?
                .Where(e => e.Id is not null && Lost.Contains(e.LastEvent, StringComparer.OrdinalIgnoreCase))
                .Select(e => new UndeliveredEmail(e.Id!, e.LastEvent!)) ?? []
        ];
    }

    private static InboundEmail Read(string id, Received mail)
    {
        var headers = Headers(mail.Headers);
        var text = string.IsNullOrWhiteSpace(mail.Text) ? MailText.FromHtml(mail.Html) : mail.Text;

        // We do not keep files. Saying so beats a reply that mentions a flyer nobody can find.
        var files = (mail.Attachments ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a.Filename) && !string.Equals(a.Disposition, "inline", StringComparison.OrdinalIgnoreCase))
            .Select(a => a.Filename!)
            .ToList();
        if (files.Count > 0) text = $"{text}\n\n(Attached, and not kept here: {string.Join(", ", files)})".Trim();

        return new InboundEmail(
            // The header has their name with the address; the field has the address alone.
            From: headers.GetValueOrDefault("from") ?? mail.From ?? string.Empty,
            Recipients: [.. (mail.To ?? []).Concat(mail.ReceivedFor ?? []).Concat(mail.Cc ?? [])],
            Subject: mail.Subject ?? string.Empty,
            TextBody: text,
            MessageId: mail.MessageId ?? headers.GetValueOrDefault("message-id"),
            InReplyTo: headers.GetValueOrDefault("in-reply-to"),
            ReceivedAt: DateTimeOffset.TryParse(mail.CreatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null)
        {
            ProviderId = id,
            IsAutomatic = IsAutomatic(headers, mail.Subject),
            FailsChecks = string.Equals(mail.Authentication?.Dmarc, "fail", StringComparison.OrdinalIgnoreCase)
        };
    }

    /// <summary>
    /// "I am out until Monday" and the like: mail nobody wrote to us. RFC 3834
    /// has a header for it, which most programs send; the subjects are for
    /// those that do not.
    /// </summary>
    private static bool IsAutomatic(Dictionary<string, string> headers, string? subject)
    {
        if (headers.TryGetValue("auto-submitted", out var auto) && !auto.StartsWith("no", StringComparison.OrdinalIgnoreCase)) return true;
        if (headers.ContainsKey("x-autoreply") || headers.ContainsKey("x-autorespond")) return true;
        if (headers.TryGetValue("precedence", out var precedence)
            && precedence.Trim().ToLowerInvariant() is "auto_reply" or "bulk" or "junk") return true;

        string[] starts = ["automatic reply", "auto-reply", "autoreply", "auto reply", "out of office"];
        return starts.Any(s => subject?.TrimStart().StartsWith(s, StringComparison.OrdinalIgnoreCase) == true);
    }

    /// <summary>Header names in any case, and the first value of one sent more than once.</summary>
    private static Dictionary<string, string> Headers(Dictionary<string, JsonElement>? raw)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in raw ?? [])
        {
            var first = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().FirstOrDefault() : value;
            if (first.ValueKind == JsonValueKind.String && first.GetString() is { Length: > 0 } text) headers[name] = text;
        }

        return headers;
    }

    private sealed record Page(
        [property: JsonPropertyName("data")] IReadOnlyList<Listed>? Data,
        [property: JsonPropertyName("has_more")] bool HasMore);

    private sealed record Listed(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("last_event")] string? LastEvent);

    private sealed record Received(
        [property: JsonPropertyName("from")] string? From,
        [property: JsonPropertyName("to")] IReadOnlyList<string>? To,
        [property: JsonPropertyName("cc")] IReadOnlyList<string>? Cc,
        [property: JsonPropertyName("received_for")] IReadOnlyList<string>? ReceivedFor,
        [property: JsonPropertyName("created_at")] string? CreatedAt,
        [property: JsonPropertyName("subject")] string? Subject,
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("html")] string? Html,
        [property: JsonPropertyName("message_id")] string? MessageId,
        [property: JsonPropertyName("headers")] Dictionary<string, JsonElement>? Headers,
        [property: JsonPropertyName("authentication")] Checks? Authentication,
        [property: JsonPropertyName("attachments")] IReadOnlyList<Attachment>? Attachments);

    private sealed record Checks([property: JsonPropertyName("dmarc")] string? Dmarc);

    private sealed record Attachment(
        [property: JsonPropertyName("filename")] string? Filename,
        [property: JsonPropertyName("content_disposition")] string? Disposition);
}
