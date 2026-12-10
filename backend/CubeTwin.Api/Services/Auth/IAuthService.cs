using System.Security.Claims;
using CubeTwin.Api.DTOs;

namespace CubeTwin.Api.Services.Auth;

public sealed record AuthServiceResult<T>(
    bool Succeeded,
    int StatusCode,
    T? Data = default,
    string? ErrorTitle = null,
    string? ErrorDetail = null,
    IReadOnlyList<string>? ValidationErrors = null)
{
    public static AuthServiceResult<T> Ok(T data) =>
        new(true, StatusCodes.Status200OK, data);

    public static AuthServiceResult<T> Fail(
        int statusCode,
        string title,
        string detail,
        IReadOnlyList<string>? validationErrors = null) =>
        new(false, statusCode, default, title, detail, validationErrors);
}

public interface IAuthService
{
    Task<AuthServiceResult<CurrentUserResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken ct = default);

    Task LogoutAsync();

    Task<AuthServiceResult<CurrentUserResponse>> GetCurrentUserAsync(
        ClaimsPrincipal principal,
        CancellationToken ct = default);

    Task<AuthServiceResult<ValidateInvitationResponse>> ValidateInvitationAsync(
        ValidateInvitationRequest request,
        CancellationToken ct = default);

    Task<AuthServiceResult<AcceptInvitationResponse>> AcceptInvitationAsync(
        AcceptInvitationRequest request,
        CancellationToken ct = default);
}
