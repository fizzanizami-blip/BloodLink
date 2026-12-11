using BloodLink.Domain.Identity;
using Microsoft.EntityFrameworkCore;

namespace BloodLink.Infrastructure.Persistence;

public sealed class BloodLinkDbContext(DbContextOptions<BloodLinkDbContext> options)
    : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RefreshSession> RefreshSessions => Set<RefreshSession>();

    public DbSet<BloodGroup> BloodGroups => Set<BloodGroup>();
    public DbSet<BloodGroupCompatibility> BloodGroupCompatibility => Set<BloodGroupCompatibility>();
    public DbSet<Hospital> Hospitals => Set<Hospital>();
    public DbSet<HospitalVerifier> HospitalVerifiers => Set<HospitalVerifier>();
    public DbSet<DonorProfile> DonorProfiles => Set<DonorProfile>();
    public DbSet<BloodRequest> BloodRequests => Set<BloodRequest>();
    public DbSet<DonorResponse> DonorResponses => Set<DonorResponse>();
    public DbSet<Donation> Donations => Set<Donation>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ActivityLog> ActivityLogs => Set<ActivityLog>();

    public DbSet<VerificationRequest> VerificationRequests => Set<VerificationRequest>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        CoreModel.Configure(modelBuilder);
        VerificationRequest.Configure(modelBuilder);
        modelBuilder.Entity<User>(entity =>
        {
            entity.Property(user => user.Email).HasMaxLength(254);
            entity.Property(user => user.NormalizedEmail).HasMaxLength(254);
            entity.Property(user => user.DisplayName).HasMaxLength(120);
            entity.Property(user => user.PasswordHash).HasMaxLength(512);
            entity.Property(user => user.CreatedAtUtc).HasPrecision(3);
            entity.HasIndex(user => user.NormalizedEmail).IsUnique();
        });

        modelBuilder.Entity<Role>(entity =>
        {
            entity.Property(role => role.Id).ValueGeneratedNever();
            entity.Property(role => role.Code).HasMaxLength(32);
            entity.HasIndex(role => role.Code).IsUnique();
            entity.HasData(
                new Role { Id = 1, Code = "Donor" },
                new Role { Id = 2, Code = "Requester" },
                new Role { Id = 3, Code = "Admin" });
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.HasKey(userRole => new { userRole.UserId, userRole.RoleId });
            entity.HasOne(userRole => userRole.User).WithMany(user => user.Roles)
                .HasForeignKey(userRole => userRole.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(userRole => userRole.Role).WithMany()
                .HasForeignKey(userRole => userRole.RoleId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RefreshSession>(entity =>
        {
            entity.Property(session => session.TokenHash).HasMaxLength(64).IsUnicode(false);
            entity.Property(session => session.CreatedAtUtc).HasPrecision(3);
            entity.Property(session => session.ExpiresAtUtc).HasPrecision(3);
            entity.Property(session => session.RevokedAtUtc).HasPrecision(3);
            entity.Property(session => session.RowVersion).IsRowVersion();
            entity.HasIndex(session => session.TokenHash).IsUnique();
            entity.HasIndex(session => session.FamilyId);
            entity.HasOne(session => session.User).WithMany()
                .HasForeignKey(session => session.UserId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
