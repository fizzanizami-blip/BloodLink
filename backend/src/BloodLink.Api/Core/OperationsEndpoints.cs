using System.Globalization;
using System.Security.Claims;
using BloodLink.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static BloodLink.Api.Core.CoreEndpoints;
using static BloodLink.Api.Core.RequestEndpoints;

namespace BloodLink.Api.Core;

internal static class OperationsEndpoints
{
    internal static void Map(RouteGroupBuilder routes)
    {
        routes.MapGet("/me", Me);
        routes.MapGet("/verifications", Queue);
        routes.MapPost("/verifications/{verificationId:long}/decision", Decide);
        routes.MapGet("/donations/pending", Pledges);
        routes.MapGet("/audit", AuditList);
    }

    private static async Task<IResult> Me(ClaimsPrincipal actor, BloodLinkDbContext db, CancellationToken ct) =>
        Results.Ok(new { isAdmin = actor.IsInRole("Admin"), hospitalIds = await Assignments(db, UserId(actor)).ToArrayAsync(ct) });

    private static async Task<IResult> Queue(long? afterId, int? limit, ClaimsPrincipal actor,
        BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var isAdmin = actor.IsInRole("Admin");
        var facilities = Assignments(db, UserId(actor));
        if (!isAdmin && !await facilities.AnyAsync(ct))
            return Results.Forbid();

        var now = clock.GetUtcNow().UtcDateTime;
        var pending = from review in db.VerificationRequests.AsNoTracking()
                      join request in db.BloodRequests on review.BloodRequestId equals (long?)request.Id into requests
                      from request in requests.DefaultIfEmpty()
                      join hospital in db.Hospitals on (review.HospitalId ?? (long?)request!.HospitalId) equals (long?)hospital.Id
                      where review.Status == VerificationStatus.Pending &&
                          (request == null || (request.Status <= BloodRequestStatus.PartiallyFulfilled && request.RequiredByUtc > now)) &&
                          (review.BloodRequestId == null ? isAdmin : hospital.IsVerified && (isAdmin || facilities.Contains(hospital.Id)))
                      from evidence in db.BloodRequests.Where(row => review.BloodRequestId != null
                              ? row.Id == review.BloodRequestId
                              : row.HospitalId == hospital.Id && row.Status <= BloodRequestStatus.PartiallyFulfilled && row.RequiredByUtc > now)
                          .OrderByDescending(row => row.Urgency).ThenBy(row => row.RequiredByUtc).ThenBy(row => row.Id)
                          .Take(1).DefaultIfEmpty()
                      join groupCode in db.BloodGroups on evidence!.BloodGroupId equals groupCode.Id into groups
                      from groupCode in groups.DefaultIfEmpty()
                      let priority = evidence == null ? RequestUrgency.Normal : evidence.Urgency
                      let due = evidence == null ? DateTime.MaxValue : evidence.RequiredByUtc
                      select new { review.Id, review.BloodRequestId, HospitalId = hospital.Id, hospital.Name, hospital.City, hospital.Area,
                          hospital.IsVerified, Latitude = hospital.Location.Y, Longitude = hospital.Location.X,
                          review.CreatedAtUtc, BloodGroupId = evidence == null ? null : (short?)evidence.BloodGroupId,
                          BloodGroupCode = groupCode == null ? null : groupCode.Abo + (groupCode.RhPositive ? "+" : "-"),
                          urgency = evidence == null ? null : (RequestUrgency?)evidence.Urgency,
                          units = evidence == null ? null : (short?)evidence.UnitsRequested,
                          deadline = evidence == null ? null : (DateTime?)evidence.RequiredByUtc,
                          Contact = evidence == null ? null : evidence.Contact, Notes = evidence == null ? null : evidence.Notes,
                          priority, due };
        if (afterId is { } cursorId)
        {
            var cursor = await pending.SingleOrDefaultAsync(row => row.Id == cursorId, ct);
            if (cursor is null)
                return Results.Conflict(new { error = "The verification queue changed. Refresh to continue." });
            pending = pending.Where(row => row.priority < cursor.priority ||
                (row.priority == cursor.priority && (row.due > cursor.due || (row.due == cursor.due && row.Id > cursor.Id))));
        }
        var rows = await pending.OrderByDescending(row => row.priority).ThenBy(row => row.due)
            .ThenBy(row => row.Id).Take(PageSize(limit)).ToListAsync(ct);
        return Results.Ok(rows.Select(row => new
        {
            verificationId = row.Id, requestId = row.BloodRequestId, hospitalId = row.HospitalId,
            hospitalName = row.Name, row.City, row.Area, row.IsVerified, row.Latitude, row.Longitude, row.BloodGroupId, row.BloodGroupCode, row.Contact, row.Notes,
            createdAtUtc = Utc(row.CreatedAtUtc), urgency = row.urgency?.ToString(), row.units, requiredByUtc = Utc(row.deadline)
        }));
    }

    private static async Task<IResult> Decide(long verificationId, DecisionInput input, ClaimsPrincipal actor,
        BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim();
        if (input.Approve is not { } approve || (!approve && reason is null) || reason?.Length > 500)
            return Results.BadRequest(new { error = "Provide a decision and a reason of up to 500 characters for rejection." });

        var actorId = UserId(actor);
        var isAdmin = actor.IsInRole("Admin");
        var now = clock.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var target = await db.VerificationRequests.AsNoTracking().SingleOrDefaultAsync(row => row.Id == verificationId, ct);
        if (target is null)
            return Results.NotFound();

        if (target.BloodRequestId is { } requestId)
        {
            var request = await LockRequest(db, requestId, ct);
            if (request is null || (!isAdmin && !await Assignments(db, actorId).ContainsAsync(request.HospitalId, ct)))
                return Results.NotFound();
            var review = await db.VerificationRequests.SingleAsync(row => row.Id == verificationId, ct);
            if (review.Status != VerificationStatus.Pending)
                return SameDecision(review, approve, reason);
            if (!IsOpen(request, now) || !await db.Hospitals.AnyAsync(row => row.Id == request.HospitalId && row.IsVerified, ct))
                return Results.Conflict(new { error = "The request is closed or the hospital still needs verification." });
            await RecordRequestDecision(db, request, review, actorId, approve, reason, now, ct);
        }
        else
        {
            if (!isAdmin)
                return Results.NotFound();
            var hospital = await db.Hospitals.SingleAsync(row => row.Id == target.HospitalId, ct);
            var review = await db.VerificationRequests.SingleAsync(row => row.Id == verificationId, ct);
            if (review.Status != VerificationStatus.Pending)
                return SameDecision(review, approve, reason);
            RecordDecision(review, actorId, approve, reason, now);
            hospital.IsVerified = approve;
            db.ActivityLogs.Add(new ActivityLog
            {
                ActorUserId = actorId, EntityType = "Hospital", EntityKey = hospital.Id.ToString(CultureInfo.InvariantCulture),
                Action = approve ? "HospitalVerified" : "HospitalRejected", OccurredAtUtc = now
            });

            var pending = await db.BloodRequests.Where(row => row.HospitalId == hospital.Id &&
                    row.Status <= BloodRequestStatus.PartiallyFulfilled).OrderBy(row => row.Id).Select(row => row.Id).ToListAsync(ct);
            foreach (var id in pending)
            {
                var request = await LockRequest(db, id, ct);
                if (request is null || !IsOpen(request, now))
                    continue;
                if (approve)
                {
                    Notify(db, request, request.RequesterId, NotificationType.RequestStatusChanged, now);
                    continue;
                }
                var requestReview = await db.VerificationRequests.SingleOrDefaultAsync(row =>
                    row.BloodRequestId == request.Id && row.Status == VerificationStatus.Pending, ct);
                if (requestReview is not null)
                    await RecordRequestDecision(db, request, requestReview, actorId, false, reason, now, ct);
            }
        }

        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Results.Conflict(); }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task RecordRequestDecision(BloodLinkDbContext db, BloodRequest request,
        VerificationRequest review, long actor, bool approve, string? reason, DateTime now, CancellationToken ct)
    {
        RecordDecision(review, actor, approve, reason, now);
        if (approve)
        {
            if (request.Status == BloodRequestStatus.Pending)
                request.Status = BloodRequestStatus.Searching;
            request.UpdatedAtUtc = now;
            Notify(db, request, request.RequesterId, NotificationType.RequestStatusChanged, now);
        }
        else
            await Close(db, request, BloodRequestStatus.Cancelled, now, ct);

        Audit(db, request, actor, approve ? "RequestVerified" : "RequestRejected", now, new { verificationId = review.Id });
    }

    private static void RecordDecision(VerificationRequest review, long actor, bool approve, string? reason, DateTime now)
    {
        review.Status = approve ? VerificationStatus.Verified : VerificationStatus.Rejected;
        review.ReviewedByUserId = actor;
        review.ReviewedAtUtc = now;
        review.DecisionReason = reason;
    }

    private static IResult SameDecision(VerificationRequest row, bool approve, string? reason) =>
        row.Status == (approve ? VerificationStatus.Verified : VerificationStatus.Rejected) && row.DecisionReason == reason
            ? Results.NoContent() : Results.Conflict();

    private static async Task<IResult> Pledges(long? beforeRequestId, long? beforeDonorId, int? limit, ClaimsPrincipal actor,
        BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var isAdmin = actor.IsInRole("Admin");
        var facilities = Assignments(db, UserId(actor));
        if (!isAdmin && !await facilities.AnyAsync(ct))
            return Results.Forbid();
        var now = clock.GetUtcNow().UtcDateTime;
        var rows = await (from response in db.DonorResponses
                          join request in db.BloodRequests on response.RequestId equals request.Id
                          join hospital in db.Hospitals on request.HospitalId equals hospital.Id
                          where hospital.IsVerified && (isAdmin || facilities.Contains(hospital.Id)) &&
                              db.VerificationRequests.Any(review => review.BloodRequestId == request.Id && review.Status == VerificationStatus.Verified) &&
                              request.Status <= BloodRequestStatus.PartiallyFulfilled && request.RequiredByUtc > now &&
                              response.Status == DonorResponseStatus.Accepted && response.ReservationExpiresAtUtc > now &&
                              (beforeRequestId == null || request.Id < beforeRequestId ||
                               (request.Id == beforeRequestId && response.DonorId < beforeDonorId))
                          orderby request.Id descending, response.DonorId descending
                          select new { requestId = request.Id, response.DonorId, hospitalName = hospital.Name,
                              response.RespondedAtUtc, response.ReservationExpiresAtUtc }).Take(PageSize(limit)).ToListAsync(ct);
        return Results.Ok(rows.Select(row => new { row.requestId, row.DonorId, row.hospitalName,
            respondedAtUtc = Utc(row.RespondedAtUtc), reservationExpiresAtUtc = Utc(row.ReservationExpiresAtUtc) }));
    }

    private static async Task<IResult> AuditList(long? beforeId, int? limit, ClaimsPrincipal actor, BloodLinkDbContext db,
        CancellationToken ct)
    {
        var isAdmin = actor.IsInRole("Admin");
        var facilities = Assignments(db, UserId(actor));
        if (!isAdmin && !await facilities.AnyAsync(ct))
            return Results.Forbid();
        var rows = await db.ActivityLogs.AsNoTracking().Where(row => row.Id < (beforeId ?? long.MaxValue) &&
            row.Action != "DevelopmentHospitalSeeded" &&
            (isAdmin || db.BloodRequests.Any(request => request.Id == row.RequestId && facilities.Contains(request.HospitalId))))
            .OrderByDescending(row => row.Id).Take(PageSize(limit)).ToListAsync(ct);
        return Results.Ok(rows.Select(row => new
        {
            row.Id, row.RequestId, row.ActorUserId, row.Action, row.EntityType, row.EntityKey,
            occurredAtUtc = Utc(row.OccurredAtUtc), row.DetailsJson
        }));
    }

    internal static IQueryable<long> Assignments(BloodLinkDbContext db, long userId) =>
        from assignment in db.HospitalVerifiers
        join hospital in db.Hospitals on assignment.HospitalId equals hospital.Id
        where assignment.UserId == userId && hospital.IsVerified
        select hospital.Id;

    internal sealed record DecisionInput(bool? Approve, string? Reason);
}
