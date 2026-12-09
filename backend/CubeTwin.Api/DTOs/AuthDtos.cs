using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;

namespace CubeTwin.Api.DTOs;

public record CsrfTokenResponse(string Token);

public record LoginRequest(string Email, string Password);

public record LogoutResponse(string Message);

public record CurrentUserResponse(
    Guid Id,
    string Email,
    AppRole Role,
    OperationsDesignation? OperationsDesignation,
    Guid? DriverId,
    bool MustSetPassword,
    DateTimeOffset? LastLoginAt,
    UserRole EffectiveAlertRole);

public record ValidateInvitationRequest(string Email, string Token);

public record ValidateInvitationResponse(bool Valid, string Email);

public record AcceptInvitationRequest(string Email, string Token, string Password);

public record AcceptInvitationResponse(string Message);
