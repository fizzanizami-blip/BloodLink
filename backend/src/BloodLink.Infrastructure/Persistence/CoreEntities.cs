using NetTopologySuite.Geometries;

namespace BloodLink.Infrastructure.Persistence;

public enum BloodRequestStatus : byte
{
    Pending, Searching, DonorsResponded, PartiallyFulfilled, Fulfilled, Cancelled, Expired
}

public enum RequestUrgency : byte { Normal, Urgent, Critical }
public enum DonorResponseStatus : byte { Invited, Accepted, Declined, Released, Completed }
public enum ConfirmationAuthority : byte { Requester, HospitalVerifier, Admin }
public enum NotificationPriority : byte { Normal, High }
public enum NotificationType : byte
{
    RequestInvited, DonorResponded, RequestStatusChanged, ReservationExpired, DonationConfirmed
}

public sealed class BloodGroup
{
    public short Id { get; set; }
    public required string Abo { get; set; }
    public bool RhPositive { get; set; }
}

public sealed class BloodGroupCompatibility
{
    public short DonorBloodGroupId { get; set; }
    public short RecipientBloodGroupId { get; set; }
}

public sealed class Hospital
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string City { get; set; }
    public required string Area { get; set; }
    public required Point Location { get; set; }
    public bool IsVerified { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class HospitalVerifier
{
    public long HospitalId { get; set; }
    public long UserId { get; set; }
    public long GrantedByUserId { get; set; }
    public DateTime GrantedAtUtc { get; set; }
}

public sealed class DonorProfile
{
    public long UserId { get; set; }
    public short BloodGroupId { get; set; }
    public DateOnly BirthDate { get; set; }
    public required string City { get; set; }
    public required string Area { get; set; }
    public Point? PrivateLocation { get; set; }
    public DateTime? LocationConsentAtUtc { get; set; }
    public short PreferredRadiusKm { get; set; }
    public bool IsAvailable { get; set; }
    public bool WantsRequestAlerts { get; set; }
    public DateOnly? LastReportedDonationDate { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class BloodRequest
{
    public long Id { get; set; }
    public long RequesterId { get; set; }
    public long HospitalId { get; set; }
    public short BloodGroupId { get; set; }
    public Guid ClientRequestId { get; set; }
    public short UnitsRequested { get; set; }
    public short ExternalUnitsConfirmed { get; set; }
    public BloodRequestStatus Status { get; set; }
    public RequestUrgency Urgency { get; set; }
    public DateTime RequiredByUtc { get; set; }
    public required string Contact { get; set; }
    public string? Notes { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class DonorResponse
{
    public long RequestId { get; set; }
    public long DonorId { get; set; }
    public DonorResponseStatus Status { get; set; }
    public DateTime InvitedAtUtc { get; set; }
    public DateTime? RespondedAtUtc { get; set; }
    public DateTime? ReservationExpiresAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class Donation
{
    public long Id { get; set; }
    public long RequestId { get; set; }
    public long DonorId { get; set; }
    public long HospitalId { get; set; }
    public short Units { get; set; }
    public DateTime DonatedAtUtc { get; set; }
    public DateTime ConfirmedAtUtc { get; set; }
    public long ConfirmedByUserId { get; set; }
    public ConfirmationAuthority ConfirmationAuthority { get; set; }
}

public sealed class Notification
{
    public long Id { get; set; }
    public long RecipientId { get; set; }
    public long RequestId { get; set; }
    public required string EventKey { get; set; }
    public NotificationType Type { get; set; }
    public NotificationPriority Priority { get; set; }
    public BloodRequestStatus? RequestStatus { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ReadAtUtc { get; set; }
    public DateTime? DispatchedAtUtc { get; set; }
    public int AttemptCount { get; set; }
    public DateTime NextAttemptAtUtc { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseExpiresAtUtc { get; set; }
}

public sealed class ActivityLog
{
    public long Id { get; set; }
    public long? ActorUserId { get; set; }
    public long? RequestId { get; set; }
    public required string Action { get; set; }
    public required string EntityType { get; set; }
    public required string EntityKey { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public string? DetailsJson { get; set; }
}
