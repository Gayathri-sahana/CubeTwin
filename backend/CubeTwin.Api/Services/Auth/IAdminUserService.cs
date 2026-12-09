using CubeTwin.Api.DTOs;

namespace CubeTwin.Api.Services.Auth;

public interface IAdminUserService
{
    Task<PagedResponse<AdminUserSummaryResponse>> GetUsersAsync(
        AdminUserQueryParameters query,
        CancellationToken ct = default);

    Task<AuthServiceResult<AdminUserDetailResponse>> GetUserByIdAsync(
        Guid id,
        CancellationToken ct = default);

    Task<AuthServiceResult<AdminInvitationResponse>> InviteUserAsync(
        InviteUserRequest request,
        CancellationToken ct = default);

    Task<AuthServiceResult<AdminInvitationResponse>> ResendInvitationAsync(
        Guid userId,
        CancellationToken ct = default);

    Task<AuthServiceResult<AdminUserDetailResponse>> RevokeInvitationAsync(
        Guid userId,
        Guid actorUserId,
        CancellationToken ct = default);

    Task<AuthServiceResult<AdminUserDetailResponse>> UpdateUserAsync(
        Guid userId,
        UpdateUserAccountRequest request,
        Guid actorUserId,
        CancellationToken ct = default);

    Task<AuthServiceResult<AdminUserDetailResponse>> ActivateUserAsync(
        Guid userId,
        CancellationToken ct = default);

    Task<AuthServiceResult<AdminUserDetailResponse>> DeactivateUserAsync(
        Guid userId,
        Guid actorUserId,
        CancellationToken ct = default);
}
