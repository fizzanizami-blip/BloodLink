using System.Data;
using BloodLink.Domain.Identity;
using BloodLink.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BloodLink.Api.Authentication;

internal static class AdminProvisioning
{
    internal const string Email = "admin@bloodlink.pk";
    internal static readonly string NormalizedEmail = Email.ToUpperInvariant();

    internal static async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var password = Environment.GetEnvironmentVariable("BLOODLINK_SETUP_ADMIN_PASSWORD");
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 16 or > 128)
            throw new InvalidOperationException("Set BLOODLINK_SETUP_ADMIN_PASSWORD to a password of 16–128 characters.");

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BloodLinkDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var existing = await db.Users.Include(row => row.Roles).ThenInclude(row => row.Role)
            .SingleOrDefaultAsync(row => row.NormalizedEmail == NormalizedEmail, ct);
        if (existing is not null)
        {
            if (existing.IsSuspended || !existing.Roles.Any(row => row.Role.Code == "Admin") ||
                hasher.VerifyHashedPassword(existing, existing.PasswordHash, password) == PasswordVerificationResult.Failed)
                throw new InvalidOperationException("The administrator email is already in use. Review the existing account before provisioning.");
            await transaction.CommitAsync(ct);
            return;
        }

        var roleId = await db.Roles.Where(row => row.Code == "Admin").Select(row => row.Id).SingleAsync(ct);
        var user = new User
        {
            Email = Email, NormalizedEmail = NormalizedEmail, DisplayName = "System Administrator",
            CreatedAtUtc = now, PasswordHash = ""
        };
        user.PasswordHash = hasher.HashPassword(user, password);
        user.Roles.Add(new UserRole { RoleId = roleId });
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
