using BloodLink.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BloodLink.Api.Core;

internal static class DonorEligibility
{
    internal const int IntervalDays = 90;

    internal static DateOnly Today(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(5));

    internal static bool IsAgeEligible(DateOnly birth, DateOnly today) =>
        birth <= today.AddYears(-18) && birth > today.AddYears(-66);

    internal static Task<DateTime?> LastConfirmed(BloodLinkDbContext db, long donorId, CancellationToken ct) =>
        db.Donations.Where(row => row.DonorId == donorId).MaxAsync(row => (DateTime?)row.DonatedAtUtc, ct);

    internal static DateTime? LastDonation(DateOnly? reported, DateTime? confirmed)
    {
        var reportedUtc = reported?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-5);
        return confirmed is not null && (reportedUtc is null || confirmed > reportedUtc) ? confirmed : reportedUtc;
    }
}
