using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using BloodLink.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using static BloodLink.Api.Core.CoreEndpoints;

namespace BloodLink.Api.Core;

internal static class RequestEndpoints
{
    internal static void Map(RouteGroupBuilder routes)
    {
        routes.MapPost("", Create).RequireAuthorization("Requester");
        routes.MapGet("/mine", List).RequireAuthorization("Requester");
        routes.MapGet("/{requestId:long}/tracking", Tracking).RequireAuthorization("Requester");
        routes.MapGet("/{requestId:long}", Get);
        routes.MapGet("/{requestId:long}/matches", Matches).RequireAuthorization("Requester");
        routes.MapPost("/{requestId:long}/invitations", Invite).RequireAuthorization("Requester");
        routes.MapPost("/{requestId:long}/response", Respond).RequireAuthorization("Donor");
        routes.MapPost("/{requestId:long}/withdraw", Withdraw).RequireAuthorization("Donor");
        routes.MapPost("/{requestId:long}/cancel", Cancel).RequireAuthorization("Requester");
        routes.MapPost("/{requestId:long}/external-fulfillment", ExternalFulfillment).RequireAuthorization("Requester");
        routes.MapPost("/{requestId:long}/donations/{donorId:long}/confirm", Confirm);
    }

    private static async Task<IResult> Create(RequestInput input, ClaimsPrincipal actor, BloodLinkDbContext db,
        TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var requiredBy = ToDatabaseUtc(input.RequiredByUtc);
        var contact = input.Contact?.Trim();
        var notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        var facility = input.Hospital;
        var name = facility?.Name?.Trim();
        var city = facility?.City?.Trim();
        var area = string.IsNullOrWhiteSpace(facility?.Area) ? city : facility.Area.Trim();
        if ((input.HospitalId is null) == (facility is null) ||
            (facility is not null && (name is null || name.Length is < 1 or > 160 ||
             city is null || city.Length is < 1 or > 100 || area!.Length > 120)) ||
            input.ClientRequestId == Guid.Empty || input.Units is < 1 or > 100 || !Enum.IsDefined(input.Urgency) ||
            contact is null || contact.Length is < 1 or > 120 || notes?.Length > 1000)
            return Results.BadRequest();

        var proposedLocation = facility is null ? null : PakistanLocations.Resolve(city!, area!, facility.Latitude, facility.Longitude);
        if (facility is not null && proposedLocation is null)
            return Results.BadRequest(new { error = "Choose a city from the directory or capture the hospital location." });

        var id = UserId(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.BloodRequests.FromSqlInterpolated(
            $"SELECT * FROM [BloodRequests] WITH (UPDLOCK, HOLDLOCK) WHERE [RequesterId] = {id} AND [ClientRequestId] = {input.ClientRequestId}")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            var sameFacility = existing.HospitalId == input.HospitalId;
            if (facility is not null)
            {
                var saved = await db.Hospitals.AsNoTracking().SingleAsync(row => row.Id == existing.HospitalId, ct);
                sameFacility = await db.VerificationRequests.AnyAsync(row => row.HospitalId == saved.Id && row.SubmittedByUserId == id, ct)
                    && saved.Name == name && saved.City == city && saved.Area == area
                    && saved.Location.Y == proposedLocation!.Y && saved.Location.X == proposedLocation.X;
            }
            return sameFacility && existing.BloodGroupId == input.BloodGroupId &&
                existing.UnitsRequested == input.Units && existing.Urgency == input.Urgency &&
                existing.RequiredByUtc == requiredBy && existing.Contact == contact && existing.Notes == notes
                ? Results.Ok(View(existing, true, await Facts(db, existing.Id, ct))) : Results.Conflict();
        }
        if (requiredBy <= now.AddMilliseconds(1) || !await db.BloodGroups.AnyAsync(row => row.Id == input.BloodGroupId, ct))
            return Results.BadRequest();

        long hospitalId;
        if (facility is null)
        {
            hospitalId = input.HospitalId!.Value;
            if (!await db.Hospitals.AnyAsync(row => row.Id == hospitalId && row.IsVerified, ct))
                return Results.BadRequest(new { error = "Select a verified hospital or provide a new facility." });
        }
        else
        {
            var hospital = new Hospital { Name = name!, City = city!, Area = area!,
                Location = proposedLocation!, CreatedAtUtc = now };
            db.Hospitals.Add(hospital);
            await db.SaveChangesAsync(ct);
            hospitalId = hospital.Id;
            db.VerificationRequests.Add(new VerificationRequest
                { HospitalId = hospitalId, SubmittedByUserId = id, CreatedAtUtc = now });
        }

        var request = new BloodRequest
        {
            RequesterId = id, HospitalId = hospitalId, BloodGroupId = input.BloodGroupId,
            ClientRequestId = input.ClientRequestId, UnitsRequested = input.Units, Status = BloodRequestStatus.Pending,
            Urgency = input.Urgency, RequiredByUtc = requiredBy, Contact = contact, Notes = notes,
            CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.BloodRequests.Add(request);
        await db.SaveChangesAsync(ct);
        db.VerificationRequests.Add(new VerificationRequest
            { BloodRequestId = request.Id, SubmittedByUserId = id, CreatedAtUtc = now });
        Audit(db, request, id, "RequestCreated", now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Created($"/api/requests/{request.Id}", View(request, true, await Facts(db, request.Id, ct)));
    }

    private static async Task<IResult> List(long? beforeId, int? limit, ClaimsPrincipal actor,
        BloodLinkDbContext db, CancellationToken ct)
    {
        var id = UserId(actor);
        var rows = await db.BloodRequests.AsNoTracking().Where(row =>
            row.RequesterId == id && row.Id < (beforeId ?? long.MaxValue)).OrderByDescending(row => row.Id)
            .Take(PageSize(limit)).ToListAsync(ct);
        var facts = await RequestFacts.Load(db, rows.Select(row => row.Id), ct);
        return Results.Ok(rows.Select(row => View(row, true, facts[row.Id])));
    }

    internal static async Task<IResult> ActivePledge(ClaimsPrincipal actor, BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(actor);
        var now = clock.GetUtcNow().UtcDateTime;
        var requestId = await db.DonorResponses.Where(row => row.DonorId == id &&
                row.Status == DonorResponseStatus.Accepted && row.ReservationExpiresAtUtc > now)
            .Select(row => (long?)row.RequestId).SingleOrDefaultAsync(ct);
        return requestId is { } key ? await Get(key, actor, db, clock, ct) : Results.NotFound();
    }

    private static async Task<IResult> Get(long requestId, ClaimsPrincipal actor, BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var request = await db.BloodRequests.AsNoTracking().SingleOrDefaultAsync(row => row.Id == requestId, ct);
        if (request is null)
            return Results.NotFound();

        var id = UserId(actor);
        var elevated = request.RequesterId == id || actor.IsInRole("Admin") ||
            await OperationsEndpoints.Assignments(db, id).ContainsAsync(request.HospitalId, ct);
        var responses = db.DonorResponses.AsNoTracking().Where(row => row.RequestId == requestId);
        var response = await responses.SingleOrDefaultAsync(row => row.DonorId == id, ct);
        if (!elevated && response is null)
            return Results.NotFound();

        var hospital = await db.Hospitals.AsNoTracking().SingleAsync(row => row.Id == request.HospitalId, ct);
        var distance = response is null ? null : await db.DonorProfiles.Where(row => row.UserId == id &&
                row.PrivateLocation != null && row.LocationConsentAtUtc != null)
            .Select(row => (double?)row.PrivateLocation!.Distance(hospital.Location)).SingleOrDefaultAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var canProceed = IsOpen(request, now) && await CanMatch(db, request.Id, ct);
        var canOpenDirections = response?.Status == DonorResponseStatus.Accepted &&
            response.ReservationExpiresAtUtc > now && canProceed;
        var visibleResponses = elevated ? await responses.OrderBy(row => row.DonorId).ToListAsync(ct) : null;
        return Results.Ok(new
        {
            request = View(request, elevated, await Facts(db, request.Id, ct)),
            canRespond = response?.Status == DonorResponseStatus.Invited && canProceed,
            responses = visibleResponses?.Select(row => new { row.DonorId, status = row.Status.ToString(),
                respondedAtUtc = Utc(row.RespondedAtUtc), reservationExpiresAtUtc = Utc(row.ReservationExpiresAtUtc) }),
            responseStatus = response?.Status.ToString(),
            reservationExpiresAtUtc = Utc(response?.ReservationExpiresAtUtc),
            hospital = new { hospital.Id, hospital.Name, hospital.City, hospital.Area },
            distanceBand = distance is { } meters ? DistanceBand(meters) : null,
            directions = canOpenDirections ? new { latitude = hospital.Location.Y, longitude = hospital.Location.X } : null
        });
    }

    private static async Task<IResult> Matches(long requestId, int? limit, ClaimsPrincipal actor, BloodLinkDbContext db,
        Matching matching, IDataProtectionProvider protection, TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(actor);
        var request = await db.BloodRequests.AsNoTracking().SingleOrDefaultAsync(row => row.Id == requestId && row.RequesterId == id, ct);
        if (request is null)
            return Results.NotFound();
        var now = clock.GetUtcNow().UtcDateTime;
        if (!IsOpen(request, now) || !await CanMatch(db, request.Id, ct))
            return Results.Conflict();
        var hospital = await db.Hospitals.Where(row => row.Id == request.HospitalId && row.IsVerified)
            .Select(row => row.Location).SingleOrDefaultAsync(ct);
        if (hospital is null)
            return Results.Conflict();
        var rows = await matching.Eligible(request, hospital, now).Where(row => row.WantsRequestAlerts &&
                !db.DonorResponses.Any(response => response.RequestId == requestId && response.DonorId == row.DonorId))
            .OrderBy(row => row.Meters).ThenBy(row => row.DonorId).Take(PageSize(limit)).ToListAsync(ct);
        var protector = MatchProtector(protection, requestId, id);
        return Results.Ok(rows.Select(row => new
        {
            donorReference = protector.Protect(row.DonorId.ToString(CultureInfo.InvariantCulture), TimeSpan.FromMinutes(15)),
            distanceBand = DistanceBand(row.Meters)
        }));
    }

    private static async Task<IResult> Invite(long requestId, InvitationInput input, ClaimsPrincipal actor,
        BloodLinkDbContext db, Matching matching, IDataProtectionProvider protection, TimeProvider clock, CancellationToken ct)
    {
        if (input.DonorReferences is not { Length: > 0 and <= 50 })
            return Results.BadRequest();
        var actorId = UserId(actor);
        var protector = MatchProtector(protection, requestId, actorId);
        var ids = new HashSet<long>();
        foreach (var reference in input.DonorReferences)
        {
            if (string.IsNullOrWhiteSpace(reference) || reference.Length > 1024)
                return Results.BadRequest();
            try { ids.Add(long.Parse(protector.Unprotect(reference), CultureInfo.InvariantCulture)); }
            catch (CryptographicException) { return Results.BadRequest(); }
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var request = await LockRequest(db, requestId, ct);
        if (request is null || request.RequesterId != actorId)
            return Results.NotFound();
        var now = clock.GetUtcNow().UtcDateTime;
        if (!IsOpen(request, now) || !await CanMatch(db, request.Id, ct))
            return Results.Conflict();
        var hospital = await db.Hospitals.Where(row => row.Id == request.HospitalId && row.IsVerified)
            .Select(row => row.Location).SingleOrDefaultAsync(ct);
        if (hospital is null)
            return Results.Conflict();
        var existing = await db.DonorResponses.Where(row => row.RequestId == requestId && ids.Contains(row.DonorId))
            .Select(row => row.DonorId).ToListAsync(ct);
        ids.ExceptWith(existing);
        var eligible = await matching.Eligible(request, hospital, now)
            .Where(row => row.WantsRequestAlerts && ids.Contains(row.DonorId)).Select(row => row.DonorId).ToListAsync(ct);
        if (eligible.Count != ids.Count)
            return Results.Conflict(new { error = "One or more selected matches are no longer eligible." });
        foreach (var donor in eligible)
        {
            db.DonorResponses.Add(new DonorResponse { RequestId = requestId, DonorId = donor,
                Status = DonorResponseStatus.Invited, InvitedAtUtc = now });
            Notify(db, request, donor, NotificationType.RequestInvited, now);
        }
        if (eligible.Count > 0)
            Audit(db, request, actorId, "DonorsInvited", now, new { count = eligible.Count });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { invited = eligible.Count, alreadyInvited = existing.Count });
    }

    private static async Task<IResult> Respond(long requestId, ResponseInput input, ClaimsPrincipal actor,
        BloodLinkDbContext db, Matching matching, IConfiguration configuration, TimeProvider clock, CancellationToken ct)
    {
        var donorId = UserId(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var request = await LockRequest(db, requestId, ct);
        var response = await db.DonorResponses.SingleOrDefaultAsync(row => row.RequestId == requestId && row.DonorId == donorId, ct);
        if (request is null || response is null || request.RequesterId == donorId)
            return Results.NotFound();
        var now = clock.GetUtcNow().UtcDateTime;
        if (!IsOpen(request, now) || !await CanMatch(db, request.Id, ct))
            return Results.Conflict(new { error = "This request is closed or still needs verification." });
        var target = input.Accept ? DonorResponseStatus.Accepted : DonorResponseStatus.Declined;
        if (response.Status == target && (!input.Accept || response.ReservationExpiresAtUtc > now))
            return Results.NoContent();
        if (response.Status != DonorResponseStatus.Invited)
            return Results.Conflict();

        if (input.Accept)
        {
            var hospital = await db.Hospitals.Where(row => row.Id == request.HospitalId).Select(row => row.Location).SingleAsync(ct);
            if (!await matching.Eligible(request, hospital, now).AnyAsync(row => row.DonorId == donorId, ct))
                return Results.Conflict(new { error = "This donor is unavailable, cooling down, or has another pledge." });
            var active = await db.DonorResponses.CountAsync(row => row.RequestId == requestId &&
                row.Status == DonorResponseStatus.Accepted && row.ReservationExpiresAtUtc > now, ct);
            if (await FulfilledUnits(db, request, ct) + active >= request.UnitsRequested)
                return Results.Conflict();
            var minutes = Math.Clamp(configuration.GetValue("Requests:ReservationMinutes", 60), 1, 1440);
            response.ReservationExpiresAtUtc = new DateTime(Math.Min(now.AddMinutes(minutes).Ticks, request.RequiredByUtc.Ticks), DateTimeKind.Utc);
        }

        response.Status = target;
        response.RespondedAtUtc = now;
        if (input.Accept && request.Status == BloodRequestStatus.Searching)
            request.Status = BloodRequestStatus.DonorsResponded;
        request.UpdatedAtUtc = now;
        Notify(db, request, request.RequesterId, NotificationType.DonorResponded, now);
        Audit(db, request, donorId, input.Accept ? "DonorAccepted" : "DonorDeclined", now);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException exception) when (IsUniqueConflict(exception)) { return Results.Conflict(); }
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Withdraw(long requestId, ClaimsPrincipal actor, BloodLinkDbContext db,
        TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var request = await LockRequest(db, requestId, ct);
        var response = await db.DonorResponses.SingleOrDefaultAsync(row => row.RequestId == requestId && row.DonorId == id, ct);
        if (request is null || response is null)
            return Results.NotFound();
        if (response.Status == DonorResponseStatus.Released)
            return Results.NoContent();
        var now = clock.GetUtcNow().UtcDateTime;
        if (!IsOpen(request, now) || response.Status != DonorResponseStatus.Accepted ||
            response.ReservationExpiresAtUtc <= now)
            return Results.Conflict(new { error = "This pledge is no longer active." });

        response.Status = DonorResponseStatus.Released;
        response.ReservationExpiresAtUtc = null;
        request.UpdatedAtUtc = now;
        Notify(db, request, request.RequesterId, NotificationType.DonorResponded, now, "pledge-withdrawn");
        Audit(db, request, id, "PledgeWithdrawn", now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Cancel(long requestId, ClaimsPrincipal actor, BloodLinkDbContext db,
        TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var request = await LockRequest(db, requestId, ct);
        if (request is null || request.RequesterId != id)
            return Results.NotFound();
        if (request.Status == BloodRequestStatus.Cancelled)
            return Results.NoContent();
        var now = clock.GetUtcNow().UtcDateTime;
        if (!IsOpen(request, now))
            return Results.Conflict();
        await Close(db, request, BloodRequestStatus.Cancelled, now, ct);
        Audit(db, request, id, "RequestCancelled", now);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ExternalFulfillment(long requestId, ExternalInput input, ClaimsPrincipal actor,
        BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var request = await LockRequest(db, requestId, ct);
        if (request is null || request.RequesterId != id)
            return Results.NotFound();
        if (!await CanMatch(db, request.Id, ct))
            return Results.Conflict(new { error = "Hospital and request verification are required before recording units." });
        if (input.TotalExternalUnits == request.ExternalUnitsConfirmed)
            return Results.Ok(View(request, true, await Facts(db, request.Id, ct)));
        var now = clock.GetUtcNow().UtcDateTime;
        if (!IsOpen(request, now) || input.TotalExternalUnits < request.ExternalUnitsConfirmed)
            return Results.Conflict();

        var completed = await FulfilledUnits(db, request, ct) - request.ExternalUnitsConfirmed + input.TotalExternalUnits;
        if (completed > request.UnitsRequested)
            return Results.Conflict();
        request.ExternalUnitsConfirmed = input.TotalExternalUnits;
        if (completed == request.UnitsRequested)
            await Close(db, request, BloodRequestStatus.Fulfilled, now, ct);
        else
        {
            request.Status = BloodRequestStatus.PartiallyFulfilled;
            request.UpdatedAtUtc = now;
            var active = await db.DonorResponses.Where(row => row.RequestId == requestId &&
                    row.Status == DonorResponseStatus.Accepted && row.ReservationExpiresAtUtc > now)
                .OrderByDescending(row => row.RespondedAtUtc).ThenByDescending(row => row.DonorId).ToListAsync(ct);
            foreach (var response in active.Take(Math.Max(0, active.Count - (request.UnitsRequested - completed))))
            {
                response.Status = DonorResponseStatus.Released;
                Notify(db, request, response.DonorId, NotificationType.RequestStatusChanged, now);
            }
            Notify(db, request, id, NotificationType.RequestStatusChanged, now);
        }
        Audit(db, request, id, "ExternalUnitsConfirmed", now, new { input.TotalExternalUnits });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(View(request, true, await Facts(db, request.Id, ct)));
    }

    private static async Task<IResult> Confirm(long requestId, long donorId, DonationInput input, ClaimsPrincipal actor,
        BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(actor);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var request = await LockRequest(db, requestId, ct);
        if (request is null)
            return Results.NotFound();
        var authority = request.RequesterId == id ? ConfirmationAuthority.Requester :
            actor.IsInRole("Admin") ? ConfirmationAuthority.Admin :
            await OperationsEndpoints.Assignments(db, id).ContainsAsync(request.HospitalId, ct)
                ? ConfirmationAuthority.HospitalVerifier : (ConfirmationAuthority?)null;
        if (authority is null)
            return Results.NotFound();

        var now = clock.GetUtcNow().UtcDateTime;
        var donated = ToDatabaseUtc(input.DonatedAtUtc ?? new DateTimeOffset(now));
        var existing = await db.Donations.AsNoTracking().SingleOrDefaultAsync(row => row.RequestId == requestId && row.DonorId == donorId, ct);
        if (existing is not null)
            return input.DonatedAtUtc is null || existing.DonatedAtUtc == donated
                ? Results.Ok(new { existing.Id, confirmedBy = RequestFacts.ConfirmedBy(existing.ConfirmationAuthority) }) : Results.Conflict();

        var response = await db.DonorResponses.SingleOrDefaultAsync(row => row.RequestId == requestId && row.DonorId == donorId, ct);
        if (!IsOpen(request, now) || !await CanMatch(db, request.Id, ct) || request.RequesterId == donorId ||
            response?.Status != DonorResponseStatus.Accepted ||
            response.ReservationExpiresAtUtc <= now || response.RespondedAtUtc > donated || donated > now)
            return Results.Conflict();
        var completed = await FulfilledUnits(db, request, ct) + 1;
        if (completed > request.UnitsRequested)
            return Results.Conflict();
        var donation = new Donation { RequestId = requestId, DonorId = donorId, HospitalId = request.HospitalId,
            Units = 1, DonatedAtUtc = donated, ConfirmedAtUtc = now, ConfirmedByUserId = id, ConfirmationAuthority = authority.Value };
        db.Donations.Add(donation);
        response.Status = DonorResponseStatus.Completed;
        if (completed == request.UnitsRequested)
            await Close(db, request, BloodRequestStatus.Fulfilled, now, ct);
        else
        {
            request.Status = BloodRequestStatus.PartiallyFulfilled;
            request.UpdatedAtUtc = now;
        }
        Notify(db, request, request.RequesterId, NotificationType.DonationConfirmed, now);
        Notify(db, request, donorId, NotificationType.DonationConfirmed, now);
        Audit(db, request, id, "DonationConfirmed", now, new { donorId, authority = authority.Value.ToString() });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { donation.Id, confirmedBy = RequestFacts.ConfirmedBy(donation.ConfirmationAuthority) });
    }

    internal static Task<BloodRequest?> LockRequest(BloodLinkDbContext db, long requestId, CancellationToken ct) =>
        db.BloodRequests.FromSqlInterpolated(
            $"SELECT * FROM [BloodRequests] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {requestId}").SingleOrDefaultAsync(ct);

    internal static bool IsOpen(BloodRequest row, DateTime now) => row.RequiredByUtc > now &&
        row.Status is BloodRequestStatus.Pending or BloodRequestStatus.Searching or BloodRequestStatus.DonorsResponded or BloodRequestStatus.PartiallyFulfilled;

    internal static async Task Close(BloodLinkDbContext db, BloodRequest request, BloodRequestStatus state, DateTime now, CancellationToken ct)
    {
        request.Status = state;
        request.UpdatedAtUtc = now;
        var responses = await db.DonorResponses.Where(row => row.RequestId == request.Id &&
            (row.Status == DonorResponseStatus.Accepted || row.Status == DonorResponseStatus.Invited)).ToListAsync(ct);
        foreach (var response in responses.Where(row => row.Status != DonorResponseStatus.Completed))
        {
            response.Status = DonorResponseStatus.Released;
            Notify(db, request, response.DonorId, NotificationType.RequestStatusChanged, now);
        }
        Notify(db, request, request.RequesterId, NotificationType.RequestStatusChanged, now);
    }

    internal static void Notify(BloodLinkDbContext db, BloodRequest request, long recipient, NotificationType type, DateTime now, string? eventName = null) =>
        db.Notifications.Add(new Notification { RecipientId = recipient, RequestId = request.Id,
            EventKey = (eventName is null ? "" : eventName + ":") + Guid.NewGuid().ToString("N"), Type = type, RequestStatus = request.Status,
            Priority = request.Urgency == RequestUrgency.Normal ? NotificationPriority.Normal : NotificationPriority.High,
            CreatedAtUtc = now, NextAttemptAtUtc = now });

    internal static void Audit(BloodLinkDbContext db, BloodRequest request, long? actor, string action, DateTime now, object? details = null) =>
        db.ActivityLogs.Add(new ActivityLog { ActorUserId = actor, RequestId = request.Id, Action = action, EntityType = "BloodRequest",
            EntityKey = request.Id.ToString(CultureInfo.InvariantCulture), OccurredAtUtc = now,
            DetailsJson = details is null ? null : JsonSerializer.Serialize(details) });

    private static async Task<int> FulfilledUnits(BloodLinkDbContext db, BloodRequest request, CancellationToken ct) =>
        request.ExternalUnitsConfirmed + await db.Donations.Where(row => row.RequestId == request.Id).SumAsync(row => (int)row.Units, ct);

    private static ITimeLimitedDataProtector MatchProtector(IDataProtectionProvider provider, long request, long actor) =>
        provider.CreateProtector("BloodLink.Match", request.ToString(CultureInfo.InvariantCulture),
            actor.ToString(CultureInfo.InvariantCulture)).ToTimeLimitedDataProtector();

    private static DateTime ToDatabaseUtc(DateTimeOffset value) =>
        new(value.UtcTicks / TimeSpan.TicksPerMillisecond * TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);

    private static async Task<IResult> Tracking(long requestId, ClaimsPrincipal actor, BloodLinkDbContext db,
        Matching matching, TimeProvider clock, CancellationToken ct)
    {
        var actorId = UserId(actor);
        var request = await db.BloodRequests.AsNoTracking().SingleOrDefaultAsync(row =>
            row.Id == requestId && row.RequesterId == actorId, ct);
        if (request is null)
            return Results.NotFound();
        var hospital = await db.Hospitals.AsNoTracking().SingleAsync(row => row.Id == request.HospitalId, ct);
        var review = await db.VerificationRequests.AsNoTracking().SingleOrDefaultAsync(row => row.BloodRequestId == requestId, ct);
        var responses = await db.DonorResponses.AsNoTracking().Where(row => row.RequestId == requestId)
            .OrderByDescending(row => row.RespondedAtUtc).ThenBy(row => row.DonorId).ToListAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var open = IsOpen(request, now);
        var facts = await Facts(db, request.Id, ct);
        var donations = await db.Donations.Where(row => row.RequestId == requestId).ToDictionaryAsync(row => row.DonorId, ct);
        var canMatch = open && hospital.IsVerified && review?.Status == VerificationStatus.Verified;
        int? eligibleMatches = canMatch
            ? await matching.Eligible(request, hospital.Location, now).CountAsync(row => row.WantsRequestAlerts, ct)
            : null;
        var confirmedUnits = await db.Donations.Where(row => row.RequestId == requestId).SumAsync(row => (int)row.Units, ct);
        var activePledges = open
            ? responses.Count(row => row.Status == DonorResponseStatus.Accepted && row.ReservationExpiresAtUtc > now)
            : 0;
        return Results.Ok(new
        {
            request = View(request, true, facts), hospital = new { hospital.Id, hospital.Name, hospital.City, hospital.Area, hospital.IsVerified },
            verificationStatus = review?.Status.ToString() ?? "LegacyUnreviewed", verificationReason = review?.DecisionReason,
            eligibleMatches, invited = responses.Count, activePledges, confirmedUnits,
            canMatch, canCancel = open, canRecordExternal = canMatch,
            responses = responses.Select(row => new
            {
                row.DonorId, status = row.Status.ToString(), reservationExpiresAtUtc = Utc(row.ReservationExpiresAtUtc),
                canConfirm = canMatch && row.Status == DonorResponseStatus.Accepted && row.ReservationExpiresAtUtc > now,
                confirmedBy = donations.TryGetValue(row.DonorId, out var donation)
                    ? RequestFacts.ConfirmedBy(donation.ConfirmationAuthority) : null
            })
        });
    }

    private static async Task<bool> CanMatch(BloodLinkDbContext db, long requestId, CancellationToken ct) =>
        await (from review in db.VerificationRequests
               join request in db.BloodRequests on review.BloodRequestId equals request.Id
               join hospital in db.Hospitals on request.HospitalId equals hospital.Id
               where request.Id == requestId && hospital.IsVerified && review.Status == VerificationStatus.Verified
               select review.Id).AnyAsync(ct);

    private static Task<RequestFacts> Facts(BloodLinkDbContext db, long id, CancellationToken ct) =>
        RequestFacts.Query(db).SingleAsync(row => row.Id == id, ct);

    internal static string DistanceBand(double meters) => meters switch
    {
        < 5_000 => "Under5Km", < 15_000 => "5To15Km", < 30_000 => "15To30Km",
        <= 100_000 => "30To100Km", _ => "Over100Km"
    };

    private static object View(BloodRequest row, bool revealPrivate, RequestFacts facts) => new
    {
        row.Id, row.HospitalId, row.BloodGroupId, row.UnitsRequested, row.ExternalUnitsConfirmed,
        status = row.Status.ToString(), urgency = row.Urgency.ToString(), requiredByUtc = Utc(row.RequiredByUtc),
        createdAtUtc = Utc(row.CreatedAtUtc), facts.VerificationStatus, facts.HospitalName, facts.HospitalCity,
        facts.HospitalArea, facts.IsHospitalVerified, facts.BloodGroupCode, facts.UnitsFulfilled, contact = revealPrivate ? row.Contact : null,
        notes = revealPrivate ? row.Notes : null
    };

    internal sealed record RequestInput(Guid ClientRequestId, long? HospitalId, short BloodGroupId,
        short Units, RequestUrgency Urgency, DateTimeOffset RequiredByUtc, string? Contact, string? Notes,
        HospitalInput? Hospital);
    internal sealed record HospitalInput(string? Name, string? City, string? Area, double? Latitude, double? Longitude);
    internal sealed record InvitationInput(string[]? DonorReferences);
    internal sealed record ResponseInput(bool Accept);
    internal sealed record ExternalInput(short TotalExternalUnits);
    internal sealed record DonationInput(DateTimeOffset? DonatedAtUtc);
}
