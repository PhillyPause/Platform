using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ManyHands.Data.Workers;

/// <summary>
/// Keeps partner outreach moving when nobody is looking: closes what nobody
/// answered, and on Monday morning queues each organizer's list for the week.
/// The email goes through the outbox, like every other.
/// </summary>
public sealed class PartnerWorker(
    PartnerRepository partners,
    NotificationQueries notifications,
    ILogger<PartnerWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Nine o'clock in Philadelphia. The end is for a morning the site was
    /// down, or a deploy later that day: a list for the week is worth having
    /// late, but not at supper.
    /// </summary>
    private static readonly TimeOnly Opens = new(9, 0), Ends = new(12, 0);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);

        do
        {
            try
            {
                await SweepAsync(DateTimeOffset.UtcNow, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Partner sweep failed; will retry next tick");
            }
        }
        while (await SafeWaitAsync(timer, stoppingToken));
    }

    /// <summary>Closes first, so Monday's email reports what has just closed.</summary>
    internal async Task SweepAsync(DateTimeOffset now, CancellationToken ct = default)
    {
        var closed = await partners.CloseUnansweredAsync(LocalTime.Day(now), ct);
        if (closed > 0) logger.LogInformation("Closed {Count} partner asks nobody answered", closed);

        if (!IsMondayMorning(now)) return;

        var queued = await notifications.QueuePartnersMondayAsync(LocalTime.Day(now), ct);
        if (queued > 0) logger.LogInformation("Queued {Count} Monday partner emails", queued);
    }

    internal static bool IsMondayMorning(DateTimeOffset now)
    {
        var local = LocalTime.ToLocal(now);
        return local.DayOfWeek == DayOfWeek.Monday && TimeOnly.FromDateTime(local).IsBetween(Opens, Ends);
    }

    private static async Task<bool> SafeWaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
