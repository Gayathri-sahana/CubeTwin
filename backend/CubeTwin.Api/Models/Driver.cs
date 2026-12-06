namespace CubeTwin.Api.Models;

/// <summary>
/// Represents a fleet driver registered in CubeTwin.
/// </summary>
public class Driver
{
    public Guid Id { get; set; }

    /// <summary>
    /// Auto-generated human-readable identifier (e.g., DRV-0001).
    /// </summary>
    public string DriverCode { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public string? PhoneNumber { get; set; }

    /// <summary>
    /// Sensitive driving licence number. Never expose in general lists, logs, or exports.
    /// </summary>
    public string? DrivingLicenceNumber { get; set; }

    public DateOnly? LicenceExpiryDate { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }

    public ICollection<DriverAssignment> Assignments { get; set; } = new List<DriverAssignment>();
}
