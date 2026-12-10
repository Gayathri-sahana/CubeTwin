using System.ComponentModel.DataAnnotations;

namespace CubeTwin.Api.DTOs;

public static class DriverLicenceStatus
{
    public const string NotProvided = "NotProvided";
    public const string Valid = "Valid";
    public const string ExpiringSoon = "ExpiringSoon";
    public const string Expired = "Expired";
}

public static class DriverAvailabilityStatus
{
    public const string Available = "Available";
    public const string Assigned = "Assigned";
    public const string Inactive = "Inactive";
}

public record CreateDriverRequest(
    [Required, MaxLength(120)] string FullName,
    [MaxLength(32)] string? PhoneNumber,
    [MaxLength(64)] string? DrivingLicenceNumber,
    DateOnly? LicenceExpiryDate,
    bool IsActive = true);

public record UpdateDriverRequest(
    [Required, MaxLength(120)] string FullName,
    [MaxLength(32)] string? PhoneNumber,
    [MaxLength(64)] string? DrivingLicenceNumber,
    DateOnly? LicenceExpiryDate,
    bool ClearDrivingLicence = false);

public record AssignDriverRequest(
    [Required] Guid DriverId,
    [Required] Guid TruckId);

public record AssignTruckDriverRequest(
    Guid? DriverId);

public record DriverAssignedTruckInfo(
    Guid AssignmentId,
    Guid TruckId,
    string TruckCode,
    string RegistrationNumber,
    string TruckType,
    DateTime AssignedAtUtc);

public record DriverSummaryResponse(
    Guid Id,
    string DriverCode,
    string FullName,
    string? PhoneNumber,
    bool HasDrivingLicence,
    DateOnly? LicenceExpiryDate,
    string LicenceStatus,
    bool IsActive,
    string AvailabilityStatus,
    DriverAssignedTruckInfo? CurrentAssignment,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public record DriverDetailResponse(
    Guid Id,
    string DriverCode,
    string FullName,
    string? PhoneNumber,
    bool HasDrivingLicence,
    string? MaskedDrivingLicenceNumber,
    DateOnly? LicenceExpiryDate,
    string LicenceStatus,
    bool IsActive,
    string AvailabilityStatus,
    DriverAssignedTruckInfo? CurrentAssignment,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    IReadOnlyList<DriverAssignmentHistoryResponse> AssignmentHistory);

public record DriverAssignmentHistoryResponse(
    Guid Id,
    Guid DriverId,
    string DriverCode,
    string DriverName,
    Guid TruckId,
    string TruckCode,
    string RegistrationNumber,
    DateTime AssignedAtUtc,
    DateTime? ReleasedAtUtc,
    bool IsActive);

public record TruckAssignedDriverResponse(
    Guid TruckId,
    string TruckCode,
    bool HasAssignedDriver,
    Guid? AssignmentId,
    Guid? DriverId,
    string? DriverCode,
    string? FullName,
    string? PhoneNumber,
    string? LicenceStatus,
    DateTime? AssignedAtUtc);
