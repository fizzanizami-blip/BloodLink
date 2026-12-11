using BloodLink.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace BloodLink.Api.Core;

internal sealed class Matching(BloodLinkDbContext db)
{
    internal IQueryable<MatchDistance> Eligible(BloodRequest request, Point hospital, DateTime now)
    {
        var confirmedCutoff = now.AddDays(-DonorEligibility.IntervalDays);
        var eligibleThrough = DonorEligibility.Today(confirmedCutoff);
        var today = DonorEligibility.Today(now);
        var oldest = today.AddYears(-66);
        var youngest = today.AddYears(-18);
        return from donor in db.DonorProfiles
               join user in db.Users on donor.UserId equals user.Id
               join compatibility in db.BloodGroupCompatibility on donor.BloodGroupId equals compatibility.DonorBloodGroupId
               where compatibility.RecipientBloodGroupId == request.BloodGroupId &&
                     donor.UserId != request.RequesterId && !user.IsSuspended && donor.IsAvailable && donor.WantsRequestAlerts &&
                     donor.BirthDate > oldest && donor.BirthDate <= youngest &&
                     donor.PrivateLocation != null && donor.LocationConsentAtUtc != null &&
                     (donor.LastReportedDonationDate == null || donor.LastReportedDonationDate <= eligibleThrough) &&
                     !db.Donations.Any(donation => donation.DonorId == donor.UserId && donation.DonatedAtUtc > confirmedCutoff) &&
                     !db.DonorResponses.Any(pledge => pledge.DonorId == donor.UserId &&
                         pledge.Status == DonorResponseStatus.Accepted && pledge.ReservationExpiresAtUtc > now)
               let meters = donor.PrivateLocation!.Distance(hospital)
               where meters <= 100_000 && meters <= donor.PreferredRadiusKm * 1000d
               select new MatchDistance { DonorId = donor.UserId, Meters = meters, WantsRequestAlerts = donor.WantsRequestAlerts };
    }
}

internal sealed class MatchDistance
{
    public long DonorId { get; init; }
    public double Meters { get; init; }
    public bool WantsRequestAlerts { get; init; }
}
