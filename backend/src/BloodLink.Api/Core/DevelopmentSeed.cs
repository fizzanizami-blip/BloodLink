using System.Globalization;
using System.Text.Json;
using BloodLink.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static BloodLink.Api.Core.CoreEndpoints;

namespace BloodLink.Api.Core;

internal static class DevelopmentSeed
{
    private static readonly (string Name, string City, string Area, double Lat, double Lon)[] Facilities =
    [
        ("Aga Khan University Hospital", "Karachi", "Stadium Road", 24.89278, 67.07407),
        ("Liaquat National Hospital", "Karachi", "Stadium Road", 24.8917, 67.0681),
        ("The Indus Hospital Korangi", "Karachi", "Korangi", 24.8166, 67.1104),
        ("Jinnah Postgraduate Medical Centre (JPMC)", "Karachi", "Karachi Cantonment", 24.85248, 67.04591),
        ("Sindh Institute of Urology and Transplantation (SIUT)", "Karachi", "Civil Hospital", 24.86083, 67.01223),
        ("Shaukat Khanum Memorial Cancer Hospital", "Lahore", "Johar Town", 31.4480976, 74.2708584),
        ("Mayo Hospital", "Lahore", "Anarkali", 31.5715431, 74.31582398),
        ("Pakistan Institute of Medical Sciences (PIMS)", "Islamabad", "G-8", 33.70221, 73.05264),
        ("Shifa International Hospital", "Islamabad", "H-8", 33.675631, 73.066718),
        ("Hayatabad Medical Complex", "Peshawar", "Hayatabad", 33.99238, 71.44984)
    ];

    internal static async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BloodLinkDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        await db.Database.MigrateAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync(
            "DECLARE @result int; EXEC @result = sp_getapplock @Resource = 'BloodLink.DevelopmentSeed', @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 15000; IF @result < 0 THROW 50001, 'Could not lock the Development seed.', 1;", ct);

        var seeded = await db.ActivityLogs.Where(row => row.Action == "DevelopmentHospitalSeeded")
            .ToListAsync(ct);
        var newMarkers = new List<(Hospital Hospital, string Source)>();
        foreach (var facility in Facilities)
        {
            var source = JsonSerializer.Serialize(facility.Name);
            var marker = seeded.FirstOrDefault(row => row.DetailsJson == source);
            var hospital = marker is not null && long.TryParse(marker.EntityKey, out var facilityId)
                ? await db.Hospitals.FindAsync([facilityId], ct) : null;
            hospital ??= await db.Hospitals.OrderBy(row => row.Id).FirstOrDefaultAsync(row =>
                row.Name == facility.Name && row.City == facility.City && row.IsVerified, ct);
            if (hospital is null)
            {
                hospital = new Hospital { Name = facility.Name, City = facility.City, Area = facility.Area,
                    Location = PointAt(facility.Lat, facility.Lon), IsVerified = true, CreatedAtUtc = now };
                db.Hospitals.Add(hospital);
            }
            if (marker is null)
                newMarkers.Add((hospital, source));
        }

        await db.SaveChangesAsync(ct);

        foreach (var (hospital, source) in newMarkers)
            db.ActivityLogs.Add(new ActivityLog { Action = "DevelopmentHospitalSeeded", EntityType = "Hospital",
                EntityKey = hospital.Id.ToString(CultureInfo.InvariantCulture), DetailsJson = source, OccurredAtUtc = now });

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
