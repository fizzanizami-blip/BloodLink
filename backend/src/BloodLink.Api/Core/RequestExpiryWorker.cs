using BloodLink.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BloodLink.Api.Core;

internal sealed class RequestExpiryWorker(IServiceScopeFactory scopes, TimeProvider clock,
    ILogger<RequestExpiryWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await Sweep(stoppingToken); }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            { logger.LogWarning("Request expiry sweep failed with {ErrorType}.", exception.GetType().Name); }
        }
    }

    private async Task Sweep(CancellationToken ct)
    {
        await using var readScope = scopes.CreateAsyncScope();
        var db = readScope.ServiceProvider.GetRequiredService<BloodLinkDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        var requests = await db.BloodRequests.Where(row => row.Status <= BloodRequestStatus.PartiallyFulfilled &&
                (row.RequiredByUtc <= now || db.DonorResponses.Any(response =>
                    response.RequestId == row.Id && response.Status == DonorResponseStatus.Accepted &&
                    response.ReservationExpiresAtUtc <= now)))
            .OrderBy(row => row.RequiredByUtc).Select(row => row.Id).Take(100).ToListAsync(ct);
        var unreviewed = await db.BloodRequests.Where(row => row.RequiredByUtc > now &&
                row.Status <= BloodRequestStatus.PartiallyFulfilled &&
                !db.VerificationRequests.Any(review => review.BloodRequestId == row.Id))
            .OrderByDescending(row => row.Urgency).ThenBy(row => row.RequiredByUtc)
            .Select(row => row.Id).Take(100).ToListAsync(ct);
        foreach (var requestId in unreviewed)
        {
            await using var scope = scopes.CreateAsyncScope();
            var writer = scope.ServiceProvider.GetRequiredService<BloodLinkDbContext>();
            await using var transaction = await writer.Database.BeginTransactionAsync(ct);
            var request = await RequestEndpoints.LockRequest(writer, requestId, ct);
            if (request is null || !RequestEndpoints.IsOpen(request, now) ||
                await writer.VerificationRequests.AnyAsync(row => row.BloodRequestId == requestId, ct))
                continue;
            writer.VerificationRequests.Add(new VerificationRequest
                { BloodRequestId = requestId, SubmittedByUserId = request.RequesterId, CreatedAtUtc = now });
            await writer.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        foreach (var requestId in requests)
        {
            await using var scope = scopes.CreateAsyncScope();
            var writer = scope.ServiceProvider.GetRequiredService<BloodLinkDbContext>();
            await using var transaction = await writer.Database.BeginTransactionAsync(ct);
            var request = await RequestEndpoints.LockRequest(writer, requestId, ct);
            if (request is null || request.Status > BloodRequestStatus.PartiallyFulfilled)
                continue;
            if (request.RequiredByUtc <= now)
            {
                await RequestEndpoints.Close(writer, request, BloodRequestStatus.Expired, now, ct);
                RequestEndpoints.Audit(writer, request, null, "RequestExpired", now);
            }
            else
            {
                var released = await writer.DonorResponses.Where(row => row.RequestId == requestId &&
                    row.Status == DonorResponseStatus.Accepted && row.ReservationExpiresAtUtc <= now).ToListAsync(ct);
                foreach (var response in released)
                {
                    response.Status = DonorResponseStatus.Released;
                    RequestEndpoints.Notify(writer, request, response.DonorId, NotificationType.ReservationExpired, now);
                    RequestEndpoints.Notify(writer, request, request.RequesterId, NotificationType.ReservationExpired, now);
                    RequestEndpoints.Audit(writer, request, null, "ReservationExpired", now, new { response.DonorId });
                }
                if (released.Count > 0)
                    request.UpdatedAtUtc = now;
            }
            await writer.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
    }
}
