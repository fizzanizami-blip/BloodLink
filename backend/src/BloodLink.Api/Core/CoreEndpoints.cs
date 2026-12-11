using System.Globalization;
using System.Security.Claims;
using BloodLink.Infrastructure.Persistence;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace BloodLink.Api.Core;

internal static class CoreEndpoints
{
    internal static void MapCoreEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api").RequireAuthorization();
        api.MapGet("/blood-groups", async (BloodLinkDbContext db, CancellationToken ct) =>
            await db.BloodGroups.OrderBy(row => row.Id).ToListAsync(ct));
        api.MapGet("/hospitals", ListHospitals);
        api.MapGet("/locations", () => PakistanLocations.Cities.Select(city =>
            new { city.Name, areas = city.Areas.Select(area => area.Name) }));
        DirectoryEndpoints.Map(api.MapGroup("/admin").RequireAuthorization("Admin"));
        var admin = api.MapGroup("/admin/hospitals").RequireAuthorization("Admin");
        admin.MapPost("", AddHospital);
        admin.MapPut("/{hospitalId:long}/verifiers/{userId:long}", AssignVerifier);
        admin.MapDelete("/{hospitalId:long}/verifiers/{userId:long}", RemoveVerifier);
        var donor = api.MapGroup("/donors/me").RequireAuthorization("Donor");
        donor.MapGet("", GetDonor);
        donor.MapPut("", PutDonor);
        donor.MapGet("/requests", DonorInbox);
        donor.MapGet("/active-pledge", RequestEndpoints.ActivePledge);
        donor.MapGet("/donations", DonorHistory);
        api.MapGet("/notifications", Inbox);
        api.MapGet("/notifications/unread-count", UnreadCount);
        api.MapPut("/notifications/read", MarkAllRead);
        api.MapPut("/notifications/{notificationId:long}/read", MarkRead);
        RequestEndpoints.Map(api.MapGroup("/requests"));
        OperationsEndpoints.Map(api.MapGroup("/operations"));
        GuidanceEndpoints.Map(api);
        app.MapHub<NotificationHub>("/hubs/notifications", options => options.CloseOnAuthenticationExpiration = true);
    }

    internal static long UserId(ClaimsPrincipal principal) =>
        long.Parse(principal.FindFirstValue("sub")!, NumberStyles.None, CultureInfo.InvariantCulture);

    internal static int PageSize(int? limit) => Math.Clamp(limit ?? 25, 1, 100);

    internal static bool Coordinates(double latitude, double longitude) =>
        double.IsFinite(latitude) && double.IsFinite(longitude) &&
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;

    internal static Point PointAt(double latitude, double longitude) => new(longitude, latitude) { SRID = 4326 };

    internal static bool IsUniqueConflict(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private static async Task<IResult> ListHospitals(string? q, long? afterId, int? limit, BloodLinkDbContext db, CancellationToken ct)
    {
        q = q?.Trim();
        if (q?.Length > 100)
            return Results.BadRequest();
        var rows = await db.Hospitals.AsNoTracking()
            .Where(row => row.IsVerified && row.Id > (afterId ?? 0) &&
                (q == null || row.Name.Contains(q) || row.City.Contains(q) || row.Area.Contains(q)))
            .OrderBy(row => row.Id).Take(PageSize(limit)).ToListAsync(ct);
        return Results.Ok(rows.Select(row => new { row.Id, row.Name, row.City, row.Area, row.IsVerified }));
    }

    private static Task<IResult> AddHospital(HospitalInput input, BloodLinkDbContext db, TimeProvider clock, CancellationToken ct) =>
        SaveHospital(null, input, db, clock, ct);

    internal static async Task<IResult> SaveHospital(long? hospitalId, HospitalInput input, BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var name = input.Name?.Trim();
        var city = input.City?.Trim();
        var area = input.Area?.Trim();
        if (name is null || name.Length is < 1 or > 160 || city is null || city.Length is < 1 or > 100 ||
            area is null || area.Length is < 1 or > 120)
            return Results.BadRequest(new { error = "Enter a hospital name, city and area." });

        var row = hospitalId is { } id ? await db.Hospitals.FindAsync([id], ct) : null;
        if (hospitalId != null && row is null)
            return Results.NotFound();
        var location = row is not null && row.City == city && row.Area == area &&
            (input.Latitude is null || input.Longitude is null) ? row.Location :
            PakistanLocations.Resolve(city, area, input.Latitude, input.Longitude);
        if (location is null)
            return Results.BadRequest(new { error = "Choose a city from the directory or capture the hospital location." });

        if (row is null)
        {
            row = new Hospital { Name = name, City = city, Area = area, Location = location,
                IsVerified = input.IsVerified, CreatedAtUtc = clock.GetUtcNow().UtcDateTime };
            db.Hospitals.Add(row);
        }
        else
        {
            if (!row.IsVerified)
                return Results.Conflict(new { error = "Review this proposed hospital in the verification queue." });
            row.Name = name;
            row.City = city;
            row.Area = area;
            row.Location = location;
        }
        await db.SaveChangesAsync(ct);
        return Results.Json(HospitalView(row), statusCode: hospitalId is null ? 201 : 200);
    }

    private static async Task<IResult> AssignVerifier(long hospitalId, long userId, ClaimsPrincipal principal,
        BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (!await db.Hospitals.AnyAsync(row => row.Id == hospitalId && row.IsVerified, ct) ||
            !await db.Users.AnyAsync(row => row.Id == userId && !row.IsSuspended, ct))
            return Results.NotFound();
        if (await db.HospitalVerifiers.AnyAsync(row => row.HospitalId == hospitalId && row.UserId == userId, ct))
            return Results.NoContent();
        db.HospitalVerifiers.Add(new HospitalVerifier { HospitalId = hospitalId, UserId = userId,
            GrantedByUserId = UserId(principal), GrantedAtUtc = clock.GetUtcNow().UtcDateTime });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (IsUniqueConflict(error)) { return Results.NoContent(); }
        return Results.NoContent();
    }

    private static async Task<IResult> RemoveVerifier(long hospitalId, long userId, BloodLinkDbContext db, CancellationToken ct)
    {
        await db.HospitalVerifiers.Where(row => row.HospitalId == hospitalId && row.UserId == userId).ExecuteDeleteAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetDonor(ClaimsPrincipal principal, BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(principal);
        var donor = await db.DonorProfiles.AsNoTracking().SingleOrDefaultAsync(row => row.UserId == id, ct);
        return donor is null ? Results.NotFound() : Results.Ok(await DonorView(db, donor, clock.GetUtcNow().UtcDateTime, ct));
    }

    private static async Task<IResult> PutDonor(DonorInput input, ClaimsPrincipal principal,
        BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DonorEligibility.Today(now);
        var city = input.City?.Trim();
        var area = input.Area?.Trim();
        if (city is null || city.Length is < 1 or > 100 || area is null || area.Length is < 1 or > 120 ||
            input.LastReportedDonationDate > today || input.LastReportedDonationDate < input.BirthDate ||
            input.PreferredRadiusKm is < 1 or > 100 ||
            !await db.BloodGroups.AnyAsync(row => row.Id == input.BloodGroupId, ct))
            return Results.BadRequest(new { error = "Check the blood group, location, last donation date and search radius." });
        if (!DonorEligibility.IsAgeEligible(input.BirthDate, today))
            return Results.BadRequest(new { error = "Donors must be between 18 and 65 years old." });

        var id = UserId(principal);
        var donor = await db.DonorProfiles.SingleOrDefaultAsync(row => row.UserId == id, ct);
        var location = input.LocationConsent ? PakistanLocations.Resolve(city, area, input.Latitude, input.Longitude) : null;
        if (location is null && input.LocationConsent && donor?.City == city && donor.Area == area)
            location = donor.PrivateLocation;
        var acceptsInvitations = input.AcceptsInvitations ?? input.WantsRequestAlerts;
        if (input.IsAvailable && (!acceptsInvitations || location is null))
            return Results.BadRequest(new { error = "To become available, allow invitations and save a location." });
        if (donor is null)
        {
            donor = new DonorProfile { UserId = id, City = city, Area = area };
            db.DonorProfiles.Add(donor);
        }
        donor.BloodGroupId = input.BloodGroupId;
        donor.BirthDate = input.BirthDate;
        donor.City = city;
        donor.Area = area;
        donor.PreferredRadiusKm = input.PreferredRadiusKm;
        donor.IsAvailable = input.IsAvailable;
        donor.WantsRequestAlerts = acceptsInvitations;
        donor.LastReportedDonationDate = input.LastReportedDonationDate;
        donor.LocationConsentAtUtc = input.LocationConsent ? donor.LocationConsentAtUtc ?? now : null;
        donor.PrivateLocation = location;
        donor.UpdatedAtUtc = now;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException error) when (error is DbUpdateConcurrencyException || IsUniqueConflict(error))
        { return Results.Conflict(); }
        return Results.Ok(await DonorView(db, donor, now, ct));
    }

    private static async Task<IResult> DonorInbox(long? beforeId, int? limit, ClaimsPrincipal principal,
        BloodLinkDbContext db, CancellationToken ct)
    {
        var id = UserId(principal);
        var rows = await db.DonorResponses.AsNoTracking().Where(row => row.DonorId == id &&
            row.RequestId < (beforeId ?? long.MaxValue)).OrderByDescending(row => row.RequestId)
            .Take(PageSize(limit)).ToListAsync(ct);
        var facts = await RequestFacts.Load(db, rows.Select(row => row.RequestId), ct);
        var distances = await DonorDistances(db, id, facts.Keys.ToArray(), ct);
        return Results.Ok(rows.Select(row =>
        {
            var f = facts[row.RequestId];
            return new { row.RequestId, status = row.Status.ToString(), f.HospitalName, f.HospitalCity, f.HospitalArea,
                f.BloodGroupCode, f.Urgency, f.UnitsRequested, f.UnitsFulfilled, f.VerificationStatus,
                distanceBand = distances.GetValueOrDefault(row.RequestId), invitedAtUtc = Utc(row.InvitedAtUtc),
                reservationExpiresAtUtc = Utc(row.ReservationExpiresAtUtc) };
        }));
    }

    private static async Task<IResult> DonorHistory(long? beforeId, int? limit, ClaimsPrincipal principal,
        BloodLinkDbContext db, CancellationToken ct)
    {
        var id = UserId(principal);
        var rows = await db.Donations.AsNoTracking().Where(row => row.DonorId == id &&
            row.Id < (beforeId ?? long.MaxValue)).OrderByDescending(row => row.Id).Take(PageSize(limit)).ToListAsync(ct);
        var facts = await RequestFacts.Load(db, rows.Select(row => row.RequestId), ct);
        var distances = await DonorDistances(db, id, facts.Keys.ToArray(), ct);
        return Results.Ok(rows.Select(row =>
        {
            var f = facts[row.RequestId];
            return new { row.Id, row.RequestId, row.HospitalId, row.Units, f.HospitalName, f.HospitalCity, f.HospitalArea,
                f.BloodGroupCode, f.Urgency, f.UnitsRequested, f.UnitsFulfilled, f.VerificationStatus,
                distanceBand = distances.GetValueOrDefault(row.RequestId),
                confirmedBy = RequestFacts.ConfirmedBy(row.ConfirmationAuthority),
                donatedAtUtc = Utc(row.DonatedAtUtc), confirmedAtUtc = Utc(row.ConfirmedAtUtc) };
        }));
    }

    private static Task<Dictionary<long, string>> DonorDistances(BloodLinkDbContext db, long id, long[] requestIds, CancellationToken ct) =>
        requestIds.Length == 0 ? Task.FromResult(new Dictionary<long, string>()) :
            (from request in db.BloodRequests
             join hospital in db.Hospitals on request.HospitalId equals hospital.Id
             from donor in db.DonorProfiles
             where requestIds.Contains(request.Id) && donor.UserId == id &&
                 donor.PrivateLocation != null && donor.LocationConsentAtUtc != null
             select new { request.Id, Meters = donor.PrivateLocation!.Distance(hospital.Location) })
            .ToDictionaryAsync(row => row.Id, row => RequestEndpoints.DistanceBand(row.Meters), ct);

    private static async Task<IResult> Inbox(long? beforeId, int? limit, bool? unreadOnly, string? priority,
        ClaimsPrincipal principal, BloodLinkDbContext db, CancellationToken ct)
    {
        NotificationPriority? selected = null;
        if (priority is not null)
        {
            if (!Enum.TryParse<NotificationPriority>(priority, true, out var parsed) || !Enum.IsDefined(parsed))
                return Results.BadRequest();
            selected = parsed;
        }
        var id = UserId(principal);
        var rows = await db.Notifications.AsNoTracking().Where(row => row.RecipientId == id &&
            row.Id < (beforeId ?? long.MaxValue) && (unreadOnly != true || row.ReadAtUtc == null) &&
            (selected == null || row.Priority == selected)).OrderByDescending(row => row.Id)
            .Take(PageSize(limit)).ToListAsync(ct);
        var facts = await RequestFacts.Load(db, rows.Select(row => row.RequestId), ct);
        return Results.Ok(rows.Select(row => new { notification = NotificationMessage.From(row, facts[row.RequestId]),
            readAtUtc = Utc(row.ReadAtUtc) }));
    }

    private static async Task<IResult> UnreadCount(ClaimsPrincipal actor, BloodLinkDbContext db, CancellationToken ct)
    {
        var id = UserId(actor);
        return Results.Ok(new { count = await db.Notifications.CountAsync(row => row.RecipientId == id && row.ReadAtUtc == null, ct) });
    }

    private static async Task<IResult> MarkAllRead(ClaimsPrincipal actor, BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(actor);
        var now = clock.GetUtcNow().UtcDateTime;
        await db.Notifications.Where(row => row.RecipientId == id && row.ReadAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ReadAtUtc, now), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> MarkRead(long notificationId, ClaimsPrincipal principal,
        BloodLinkDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var id = UserId(principal);
        var now = clock.GetUtcNow().UtcDateTime;
        var count = await db.Notifications.Where(row => row.Id == notificationId && row.RecipientId == id)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.ReadAtUtc, row => row.ReadAtUtc ?? now), ct);
        return count == 0 ? Results.NotFound() : Results.NoContent();
    }

    internal static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
    internal static DateTime? Utc(DateTime? value) => value is { } date ? Utc(date) : null;

    private static object HospitalView(Hospital row) => new { row.Id, row.Name, row.City, row.Area,
        latitude = row.Location.Y, longitude = row.Location.X, row.IsVerified };
    private static async Task<object> DonorView(BloodLinkDbContext db, DonorProfile row, DateTime now, CancellationToken ct)
    {
        var confirmed = await DonorEligibility.LastConfirmed(db, row.UserId, ct);
        var last = DonorEligibility.LastDonation(row.LastReportedDonationDate, confirmed);
        var next = last?.AddDays(DonorEligibility.IntervalDays);
        var daysRemaining = next is { } date && date > now ? (int)Math.Ceiling((date - now).TotalDays) : 0;
        var hasSavedLocation = row.PrivateLocation is not null && row.LocationConsentAtUtc is not null;
        return new { row.BloodGroupId, row.BirthDate, row.City, row.Area, row.PreferredRadiusKm,
            isAvailable = row.IsAvailable && row.WantsRequestAlerts && hasSavedLocation &&
                DonorEligibility.IsAgeEligible(row.BirthDate, DonorEligibility.Today(now)),
            row.WantsRequestAlerts, acceptsInvitations = row.WantsRequestAlerts, row.LastReportedDonationDate,
            lastDonationDateUtc = Utc(last), nextEligibleDateUtc = Utc(next), daysRemaining, hasSavedLocation,
            isEligibleToDonate = daysRemaining == 0 && DonorEligibility.IsAgeEligible(row.BirthDate, DonorEligibility.Today(now)),
            latitude = row.PrivateLocation?.Y, longitude = row.PrivateLocation?.X,
            locationConsentAtUtc = Utc(row.LocationConsentAtUtc) };
    }

    internal sealed record HospitalInput(string? Name, string? City, string? Area, double? Latitude, double? Longitude, bool IsVerified);
    internal sealed record DonorInput(short BloodGroupId, DateOnly BirthDate, string? City, string? Area, bool LocationConsent,
        double? Latitude, double? Longitude, short PreferredRadiusKm, bool IsAvailable, bool WantsRequestAlerts, DateOnly? LastReportedDonationDate, bool? AcceptsInvitations);
}
