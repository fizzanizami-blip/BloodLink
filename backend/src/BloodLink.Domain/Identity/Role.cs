namespace BloodLink.Domain.Identity;

public sealed class Role
{
    public short Id { get; set; }
    public required string Code { get; set; }
}
