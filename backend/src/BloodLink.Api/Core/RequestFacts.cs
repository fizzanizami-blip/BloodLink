using BloodLink.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using static BloodLink.Api.Core.CoreEndpoints;

namespace BloodLink.Api.Core;

internal sealed class RequestFacts
{
    public long Id { get; init; }
    public long RequesterId { get; init; }
    public required string HospitalName { get; init; }
    public required string HospitalCity { get; init; }
    public required string HospitalArea { get; init; }
    public bool IsHospitalVerified { get; init; }
    public required string BloodGroupCode { get; init; }
    public RequestUrgency Priority { get; init; }
    public short UnitsRequested { get; init; }
    public short ExternalUnits { get; init; }
    public int ConfirmedUnits { get; init; }
    internal int UnitsFulfilled => ExternalUnits + ConfirmedUnits;
    public required string VerificationStatus { get; init; }
    internal string Urgency => Priority.ToString();

    internal static IQueryable<RequestFacts> Query(BloodLinkDbContext db) =>
        from request in db.BloodRequests.AsNoTracking()
        join hospital in db.Hospitals on request.HospitalId equals hospital.Id
        join groupCode in db.BloodGroups on request.BloodGroupId equals groupCode.Id
        join review in db.VerificationRequests on request.Id equals review.BloodRequestId into reviews
        from review in reviews.DefaultIfEmpty()
        select new RequestFacts
        {
            Id = request.Id, RequesterId = request.RequesterId, HospitalName = hospital.Name,
            HospitalCity = hospital.City, HospitalArea = hospital.Area, IsHospitalVerified = hospital.IsVerified,
            BloodGroupCode = groupCode.Abo + (groupCode.RhPositive ? "+" : "-"), Priority = request.Urgency,
            UnitsRequested = request.UnitsRequested, ExternalUnits = request.ExternalUnitsConfirmed,
            ConfirmedUnits = db.Donations.Count(row => row.RequestId == request.Id),
            VerificationStatus = review == null ? "LegacyUnreviewed" : review.Status == BloodLink.Infrastructure.Persistence.VerificationStatus.Verified ? "Verified" :
                review.Status == BloodLink.Infrastructure.Persistence.VerificationStatus.Rejected ? "Rejected" : "Pending"
        };

    internal static Task<Dictionary<long, RequestFacts>> Load(BloodLinkDbContext db, IEnumerable<long> ids, CancellationToken ct)
    {
        var keys = ids.Distinct().ToArray();
        return keys.Length == 0 ? Task.FromResult(new Dictionary<long, RequestFacts>()) :
            Query(db).Where(row => keys.Contains(row.Id)).ToDictionaryAsync(row => row.Id, ct);
    }

    internal static string ConfirmedBy(ConfirmationAuthority authority) => authority switch
    {
        ConfirmationAuthority.HospitalVerifier => "Verified by Hospital Staff",
        ConfirmationAuthority.Admin => "Confirmed by Admin",
        _ => "Confirmed by Requester"
    };
}