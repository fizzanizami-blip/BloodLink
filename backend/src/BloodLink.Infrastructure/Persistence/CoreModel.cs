using BloodLink.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace BloodLink.Infrastructure.Persistence;

internal static class CoreModel
{
    internal static void Configure(ModelBuilder model)
    {
        var groups = new[] { "O", "A", "B", "AB" }
            .SelectMany((abo, index) => new[]
            {
                new BloodGroup { Id = (short)(index * 2 + 1), Abo = abo },
                new BloodGroup { Id = (short)(index * 2 + 2), Abo = abo, RhPositive = true }
            }).ToArray();
        model.Entity<BloodGroup>(e =>
        {
            e.ToTable("BloodGroups", t => t.HasCheckConstraint("CK_BloodGroups_Abo", "[Abo] IN ('O', 'A', 'B', 'AB')"));
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Abo).HasMaxLength(2).IsUnicode(false);
            e.HasIndex(x => new { x.Abo, x.RhPositive }).IsUnique();
            e.HasData(groups);
        });
        model.Entity<BloodGroupCompatibility>(e =>
        {
            e.ToTable("BloodGroupCompatibility");
            e.HasKey(x => new { x.DonorBloodGroupId, x.RecipientBloodGroupId });
            e.HasOne<BloodGroup>().WithMany().HasForeignKey(x => x.DonorBloodGroupId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BloodGroup>().WithMany().HasForeignKey(x => x.RecipientBloodGroupId).OnDelete(DeleteBehavior.Restrict);
            e.HasData(from donor in groups
                      from recipient in groups
                      where (!donor.RhPositive || recipient.RhPositive) &&
                            (donor.Abo == "O" || recipient.Abo == "AB" || donor.Abo == recipient.Abo)
                      select new BloodGroupCompatibility
                      {
                          DonorBloodGroupId = donor.Id,
                          RecipientBloodGroupId = recipient.Id
                      });
        });
        model.Entity<Hospital>(e =>
        {
            e.ToTable("Hospitals", t => t.HasCheckConstraint("CK_Hospitals_Location", "[Location].STSrid = 4326 AND [Location].STIsEmpty() = 0"));
            e.Property(x => x.Name).HasMaxLength(160);
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.Area).HasMaxLength(120);
            e.Property(x => x.Location).HasColumnType("geography");
            e.HasIndex(x => new { x.City, x.IsVerified });
        });
        model.Entity<HospitalVerifier>(e =>
        {
            e.ToTable("HospitalVerifiers");
            e.HasKey(x => new { x.HospitalId, x.UserId });
            e.HasOne<Hospital>().WithMany().HasForeignKey(x => x.HospitalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.GrantedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        model.Entity<DonorProfile>(e =>
        {
            e.ToTable("DonorProfiles", t =>
            {
                t.HasCheckConstraint("CK_DonorProfiles_Radius", "[PreferredRadiusKm] BETWEEN 1 AND 100");
                t.HasCheckConstraint("CK_DonorProfiles_Location", "[PrivateLocation] IS NULL OR ([LocationConsentAtUtc] IS NOT NULL AND [PrivateLocation].STSrid = 4326 AND [PrivateLocation].STIsEmpty() = 0)");
            });
            e.HasKey(x => x.UserId);
            e.Property(x => x.UserId).ValueGeneratedNever();
            e.Property(x => x.City).HasMaxLength(100);
            e.Property(x => x.Area).HasMaxLength(120);
            e.Property(x => x.PrivateLocation).HasColumnType("geography");
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne<User>().WithOne().HasForeignKey<DonorProfile>(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BloodGroup>().WithMany().HasForeignKey(x => x.BloodGroupId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.IsAvailable, x.BloodGroupId });
        });
        model.Entity<BloodRequest>(e =>
        {
            e.ToTable("BloodRequests", t =>
            {
                t.HasCheckConstraint("CK_BloodRequests_Units", "[UnitsRequested] > 0 AND [ExternalUnitsConfirmed] BETWEEN 0 AND [UnitsRequested]");
                t.HasCheckConstraint("CK_BloodRequests_Status", "[Status] BETWEEN 0 AND 6");
                t.HasCheckConstraint("CK_BloodRequests_Urgency", "[Urgency] BETWEEN 0 AND 2");
                t.HasCheckConstraint("CK_BloodRequests_Deadline", "[RequiredByUtc] > [CreatedAtUtc]");
            });
            e.Property(x => x.Contact).HasMaxLength(120);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RequesterId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Hospital>().WithMany().HasForeignKey(x => x.HospitalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BloodGroup>().WithMany().HasForeignKey(x => x.BloodGroupId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.RequesterId, x.ClientRequestId }).IsUnique();
            e.HasIndex(x => new { x.RequesterId, x.CreatedAtUtc });
            e.HasIndex(x => new { x.Status, x.RequiredByUtc });
        });
        model.Entity<DonorResponse>(e =>
        {
            e.ToTable("DonorResponses", t =>
            {
                t.HasCheckConstraint("CK_DonorResponses_Status", "[Status] BETWEEN 0 AND 4");
                t.HasCheckConstraint("CK_DonorResponses_Reservation", "[Status] <> 1 OR [ReservationExpiresAtUtc] IS NOT NULL");
            });
            e.HasKey(x => new { x.RequestId, x.DonorId });
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne<BloodRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DonorProfile>().WithMany().HasForeignKey(x => x.DonorId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.DonorId, x.Status });
            e.HasIndex(x => new { x.Status, x.ReservationExpiresAtUtc });
            e.HasIndex(x => x.DonorId, "IX_DonorResponses_ActiveDonor").IsUnique().HasFilter("[Status] = 1");
        });
        model.Entity<Donation>(e =>
        {
            e.ToTable("Donations", t =>
            {
                t.HasCheckConstraint("CK_Donations_Units", "[Units] = 1");
                t.HasCheckConstraint("CK_Donations_Confirmation", "[ConfirmedAtUtc] >= [DonatedAtUtc] AND [ConfirmationAuthority] BETWEEN 0 AND 2");
            });
            e.HasOne<DonorResponse>().WithOne().HasForeignKey<Donation>(x => new { x.RequestId, x.DonorId }).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Hospital>().WithMany().HasForeignKey(x => x.HospitalId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ConfirmedByUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.DonorId, x.DonatedAtUtc });
        });
        model.Entity<Notification>(e =>
        {
            e.ToTable("Notifications", t =>
            {
                t.HasCheckConstraint("CK_Notifications_Type", "[Type] BETWEEN 0 AND 4 AND [Priority] BETWEEN 0 AND 1");
                t.HasCheckConstraint("CK_Notifications_Dispatch", "[AttemptCount] >= 0 AND (([LeaseId] IS NULL AND [LeaseExpiresAtUtc] IS NULL) OR ([LeaseId] IS NOT NULL AND [LeaseExpiresAtUtc] IS NOT NULL))");
            });
            e.Property(x => x.EventKey).HasMaxLength(128).IsUnicode(false);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RecipientId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BloodRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.RecipientId, x.EventKey }).IsUnique();
            e.HasIndex(x => new { x.RecipientId, x.Id });
            e.HasIndex(x => new { x.RecipientId, x.ReadAtUtc, x.Priority, x.Id });
            e.HasIndex(x => new { x.NextAttemptAtUtc, x.Id }).HasFilter("[DispatchedAtUtc] IS NULL");
        });
        model.Entity<ActivityLog>(e =>
        {
            e.ToTable("ActivityLogs");
            e.Property(x => x.Action).HasMaxLength(64).IsUnicode(false);
            e.Property(x => x.EntityType).HasMaxLength(48).IsUnicode(false);
            e.Property(x => x.EntityKey).HasMaxLength(80).IsUnicode(false);
            e.Property(x => x.DetailsJson).HasMaxLength(2000);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BloodRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.RequestId, x.OccurredAtUtc });
            e.HasIndex(x => new { x.ActorUserId, x.OccurredAtUtc });
        });

        foreach (var property in model.Model.GetEntityTypes().SelectMany(entity => entity.GetProperties())
                     .Where(property => property.ClrType == typeof(DateTime) || property.ClrType == typeof(DateTime?)))
        {
            property.SetPrecision(3);
        }
    }
}
