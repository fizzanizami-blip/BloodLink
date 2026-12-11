using BloodLink.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace BloodLink.Api.Core;

[Authorize]
internal sealed class NotificationHub : Hub<INotificationClient>;

public interface INotificationClient
{
    Task NotificationReceived(NotificationMessage message);
}

public sealed record NotificationMessage(long NotificationId, string Type, long RequestId,
    string? RequestStatus, string Priority, DateTime OccurredAtUtc, string HospitalName, string HospitalCity,
    string HospitalArea, string BloodGroupCode, string Urgency, int UnitsRequested, int UnitsFulfilled,
    string VerificationStatus, string Destination)
{
    internal static NotificationMessage From(Notification row, RequestFacts facts) => new(row.Id, row.EventKey.StartsWith("pledge-withdrawn:", StringComparison.Ordinal) ? "PledgeWithdrawn" : row.Type.ToString(),
        row.RequestId, row.RequestStatus?.ToString(), row.Priority.ToString(),
        DateTime.SpecifyKind(row.CreatedAtUtc, DateTimeKind.Utc), facts.HospitalName, facts.HospitalCity, facts.HospitalArea,
        facts.BloodGroupCode, facts.Urgency, facts.UnitsRequested, facts.UnitsFulfilled, facts.VerificationStatus,
        row.RecipientId == facts.RequesterId ? "Tracker" : "DonorRequest");
}

internal sealed class NotificationUserIdProvider : IUserIdProvider
{
    public string? GetUserId(HubConnectionContext connection) => connection.User?.FindFirst("sub")?.Value;
}

internal sealed class NotificationDispatcher(IServiceScopeFactory scopes,
    IHubContext<NotificationHub, INotificationClient> hub, TimeProvider clock,
    ILogger<NotificationDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await DispatchAsync(stoppingToken); }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Notification dispatch batch failed with {ErrorType}.", error.GetType().Name);
            }
        }
    }

    private async Task DispatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BloodLinkDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        var pending = db.Notifications.Where(row => row.DispatchedAtUtc == null &&
            row.NextAttemptAtUtc <= now && (row.LeaseExpiresAtUtc == null || row.LeaseExpiresAtUtc <= now));
        var candidates = await pending.AsNoTracking().OrderBy(row => row.NextAttemptAtUtc)
            .ThenBy(row => row.Id).Take(50).ToListAsync(cancellationToken);
        var facts = await RequestFacts.Load(db, candidates.Select(row => row.RequestId), cancellationToken);
        foreach (var row in candidates)
        {
            var lease = Guid.NewGuid();
            var leaseExpires = clock.GetUtcNow().UtcDateTime.AddSeconds(30);
            var claimed = await pending.Where(item => item.Id == row.Id).ExecuteUpdateAsync(update => update
                .SetProperty(item => item.LeaseId, lease)
                .SetProperty(item => item.LeaseExpiresAtUtc, leaseExpires)
                .SetProperty(item => item.AttemptCount, item => item.AttemptCount + 1), cancellationToken);
            if (claimed == 0)
                continue;

            var owned = db.Notifications.Where(item => item.Id == row.Id && item.LeaseId == lease);
            try
            {
                await hub.Clients.User(row.RecipientId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                    .NotificationReceived(NotificationMessage.From(row, facts[row.RequestId]))
                    .WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
                var dispatchedAt = clock.GetUtcNow().UtcDateTime;
                await owned.ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.DispatchedAtUtc, dispatchedAt)
                    .SetProperty(item => item.LeaseId, (Guid?)null)
                    .SetProperty(item => item.LeaseExpiresAtUtc, (DateTime?)null), cancellationToken);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                var retryAt = clock.GetUtcNow().UtcDateTime.AddSeconds(Math.Pow(2, Math.Min(row.AttemptCount + 1, 8)));
                await owned.ExecuteUpdateAsync(update => update
                    .SetProperty(item => item.NextAttemptAtUtc, retryAt)
                    .SetProperty(item => item.LeaseId, (Guid?)null)
                    .SetProperty(item => item.LeaseExpiresAtUtc, (DateTime?)null), cancellationToken);
                logger.LogWarning("Notification {NotificationId} dispatch failed with {ErrorType}.", row.Id, error.GetType().Name);
            }
        }
    }
}
