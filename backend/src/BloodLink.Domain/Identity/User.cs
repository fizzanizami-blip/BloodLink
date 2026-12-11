namespace BloodLink.Domain.Identity;

public sealed class User
{
    public long Id { get; set; }
    public required string Email { get; set; }
    public required string NormalizedEmail { get; set; }
    public required string DisplayName { get; set; }
    public required string PasswordHash { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public bool IsSuspended { get; set; }
    public ICollection<UserRole> Roles { get; } = new List<UserRole>();
}
