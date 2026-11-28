namespace KayipEsya.Api.Models;

public enum ReportType { Lost, Found }
public enum ReportStatus { Active, Resolved, Cancelled }

public sealed class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = "";
    public string? StudentNumber { get; set; }
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public UserRole Role { get; set; } = UserRole.User;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public ICollection<ItemReport> Reports { get; set; } = new List<ItemReport>();
}

public sealed class ItemReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnerId { get; set; }
    public AppUser Owner { get; set; } = null!;
    public ReportType ReportType { get; set; }
    public ReportStatus Status { get; set; } = ReportStatus.Active;
    // Administrative visibility is independent of the user's report lifecycle.
    public bool IsHidden { get; set; } = false;
    public string Category { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string? Color { get; set; }
    public string? Brand { get; set; }
    public string LocationText { get; set; } = "";
    // Optional, publicly visible approximate event location (never device geolocation).
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
