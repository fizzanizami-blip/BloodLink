using BloodLink.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace BloodLink.Infrastructure.Persistence;

public enum VerificationStatus : byte { Pending, Verified, Rejected }

public sealed class VerificationRequest
{
    public long Id { get; set; }
    public long? BloodRequestId { get; set; }
    public long? HospitalId { get; set; }
    public long SubmittedByUserId { get; set; }
    public long? ReviewedByUserId { get; set; }
    public VerificationStatus Status { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public string? DecisionReason { get; set; }
    public byte[] RowVersion { get; set; } = [];

    internal static void Configure(ModelBuilder model)
    {
        model.Entity<VerificationRequest>(entity =>
        {
            entity.ToTable("VerificationRequests", table =>
            {
                table.HasCheckConstraint("CK_VerificationRequests_Target",
                    "([BloodRequestId] IS NULL AND [HospitalId] IS NOT NULL) OR ([BloodRequestId] IS NOT NULL AND [HospitalId] IS NULL)");
                table.HasCheckConstraint("CK_VerificationRequests_Decision",
                    """
                    ([Status] = 0 AND [ReviewedByUserId] IS NULL AND [ReviewedAtUtc] IS NULL AND [DecisionReason] IS NULL)
                    OR ([Status] IN (1, 2) AND [ReviewedByUserId] IS NOT NULL AND [ReviewedAtUtc] IS NOT NULL
                        AND [ReviewedAtUtc] >= [CreatedAtUtc]
                        AND ([Status] = 1 OR LEN(LTRIM(RTRIM(COALESCE([DecisionReason], N'')))) > 0))
                    """);
            });
            entity.Property(row => row.CreatedAtUtc).HasPrecision(3);
            entity.Property(row => row.ReviewedAtUtc).HasPrecision(3);
            entity.Property(row => row.DecisionReason).HasMaxLength(500);
            entity.Property(row => row.RowVersion).IsRowVersion();
            entity.HasOne<BloodRequest>().WithMany().HasForeignKey(row => row.BloodRequestId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Hospital>().WithMany().HasForeignKey(row => row.HospitalId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(row => row.SubmittedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<User>().WithMany().HasForeignKey(row => row.ReviewedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(row => row.BloodRequestId).IsUnique().HasFilter("[BloodRequestId] IS NOT NULL");
            entity.HasIndex(row => row.HospitalId).IsUnique().HasFilter("[HospitalId] IS NOT NULL");
            entity.HasIndex(row => new { row.Status, row.CreatedAtUtc, row.Id });
        });
    }
}
