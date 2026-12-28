using ManyHands.Data.Email;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ManyHands.Data.Workers;

/// <summary>
/// Brings outreach replies in by asking the provider for them once a minute,
/// and finds out about messages that bounced. Asking, rather than being told
/// by a webhook, leaves no public address for anyone to post forged mail to,
/// and nothing is lost while the site is down: it is still there next time.
///
/// Registered only when there is a key to ask with (<c>Email:InboundApiKey</c>).
/// </summary>
public sealed class InboxWorker(
    ResendInbox inbox,
    CrmEmailRepository emails,
    OutreachEmail outreach,
    ILogger<InboxWorker> logger) : BackgroundService
{
    internal static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    /// <summary>A bounce is usually known in seconds, and a mail server that is only slow gives up within days.</summary>
    private static readonly TimeSpan BounceWindow = TimeSpan.FromDays(3);

    /// <summary>Enough pages to catch up after a week away, and an end to it if something is wrong.</summary>
    private const int MostPages = 5;

    /// <summary>
    /// Taken in, or impossible to: a second copy of a message we hold has an
    /// id of its own that is stored nowhere.
    /// </summary>
    private readonly HashSet<string> _done = new(StringComparer.Ordinal);

    private readonly HashSet<string> _complainedOf = new(StringComparer.Ordinal);

    private bool _failing;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);

        do
        {
            try
            {
                await CheckAsync(stoppingToken);
                if (_failing) logger.LogInformation("The inbox can be read again");
                _failing = false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // Said once, not once a minute: a wrong key stays wrong until someone changes it.
                if (!_failing) logger.LogError(ex, "Could not read the inbox; asking again every minute");
                _failing = true;
            }
        }
        while (await SafeWaitAsync(timer, stoppingToken));
    }

    /// <summary>One look: what is new comes in, oldest first, and what bounced is marked.</summary>
    internal async Task CheckAsync(CancellationToken ct = default)
    {
        foreach (var id in Enumerable.Reverse(await FindNewAsync(ct)))
        {
            try
            {
                if (await inbox.GetReceivedAsync(id, ct) is { } message) await outreach.ReceiveAsync(message, ct);
                _done.Add(id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // One bad message must not hold up the rest. It is still new next time.
                if (_complainedOf.Add(id)) logger.LogError(ex, "Could not take in received message {ProviderId}; trying again every minute", id);
            }
        }

        var watched = await emails.GetAwaitingDeliveryAsync(BounceWindow, ct);
        if (watched.Count == 0) return;

        foreach (var lost in (await inbox.ListUndeliveredAsync(ct)).Where(e => watched.Contains(e.ProviderId)))
            await outreach.UndeliveredAsync(lost.ProviderId, lost.Event, ct);
    }

    private async Task<List<string>> FindNewAsync(CancellationToken ct)
    {
        var found = new List<string>();
        string? after = null;

        for (var page = 0; page < MostPages; page++)
        {
            var (ids, more) = await inbox.ListReceivedAsync(after, ct);
            var held = await emails.GetHeldAsync(ids, ct);
            var fresh = ids.Where(id => !held.Contains(id) && !_done.Contains(id)).ToList();
            found.AddRange(fresh);

            // A page with something we already have on it is where the last look ended.
            if (!more || fresh.Count < ids.Count || ids.Count == 0) break;
            after = ids[^1];
        }

        return found;
    }

    private static async Task<bool> SafeWaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
