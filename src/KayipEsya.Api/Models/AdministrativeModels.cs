namespace KayipEsya.Api.Models;

// Roles are intentionally ordered by access level. Bootstrap privileges are
// always resolved separately from configuration and never stored in JWT claims.
public enum UserRole
{
    User = 0,
    Staff = 1,
    Moderator = 2,
    Administrator = 3
}

/// <summary>
/// Append-only record of role changes. Keep actor/target GUIDs rather than
/// personal data. No cascade FK: history must survive account deletion.
/// </summary>
public sealed class AdminAuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ActorId { get; set; }
    public Guid TargetUserId { get; set; }
    public string Action { get; set; } = "";
    public UserRole OldRole { get; set; }
    public UserRole NewRole { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}
