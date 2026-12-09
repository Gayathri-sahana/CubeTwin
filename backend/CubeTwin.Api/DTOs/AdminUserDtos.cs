using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;

namespace CubeTwin.Api.DTOs;

public sealed class AdminUserQueryParameters
{
    public AppRole? Role { get; set; }
    public bool? IsActive { get; set; }
    public bool? PendingInvitation { get; set; }
    public string? Search { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public record AdminUserSummaryResponse(
    Guid Id,
    string Email,
    AppRole Role,
    OperationsDesignation? OperationsDesignation,
    Guid? DriverId,
    string? DriverCode,
    string? DriverFullName,
    bool? DriverIsActive,
    bool IsActive,
    bool MustSetPassword,
    bool EmailConfirmed,
    DateTimeOffset? LastLoginAt,
    DateTimeOffset CreatedAt);

public record AdminUserDetailResponse(
    Guid Id,
    string Email,
    AppRole Role,
    OperationsDesignation? OperationsDesignation,
    Guid? DriverId,
    string? DriverCode,
    string? DriverFullName,
    bool? DriverIsActive,
    bool IsActive,
    bool MustSetPassword,
    bool EmailConfirmed,
    bool IsLockedOut,
    DateTimeOffset? LockoutEnd,
    DateTimeOffset? LastLoginAt,
    DateTimeOffset CreatedAt,
    UserRole EffectiveAlertRole);

public record InviteUserRequest(
    string Email,
    AppRole Role,
    OperationsDesignation? OperationsDesignation = null,
    Guid? DriverId = null);

public record UpdateUserAccountRequest(
    AppRole Role,
    OperationsDesignation? OperationsDesignation = null,
    Guid? DriverId = null,
    string? Email = null);

public record AdminInvitationResponse(
    AdminUserDetailResponse User,
    string? InvitationUrl,
    DateTimeOffset ExpiresAtUtc);
