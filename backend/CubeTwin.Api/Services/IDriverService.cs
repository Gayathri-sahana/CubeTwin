using CubeTwin.Api.DTOs;
using Microsoft.AspNetCore.Mvc;

namespace CubeTwin.Api.Services;

public sealed record DriverServiceResult<T>(
    bool Succeeded,
    T? Value,
    ProblemDetails? Error)
{
    public static DriverServiceResult<T> Ok(T value) => new(true, value, null);
    public static DriverServiceResult<T> Fail(ProblemDetails error) => new(false, default, error);
}

public interface IDriverService
{
    Task<IReadOnlyList<DriverSummaryResponse>> GetAllAsync(
        string? availability = null,
        string? search = null,
        CancellationToken cancellationToken = default);

    Task<DriverDetailResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<DriverServiceResult<DriverDetailResponse>> CreateAsync(
        CreateDriverRequest request,
        CancellationToken cancellationToken = default);

    Task<DriverServiceResult<DriverDetailResponse>> UpdateAsync(
        Guid id,
        UpdateDriverRequest request,
        CancellationToken cancellationToken = default);

    Task<DriverServiceResult<DriverSummaryResponse>> ActivateAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<DriverServiceResult<DriverSummaryResponse>> DeactivateAsync(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DriverAssignmentHistoryResponse>> GetAssignmentHistoryAsync(
        Guid? driverId = null,
        Guid? truckId = null,
        CancellationToken cancellationToken = default);

    Task<DriverServiceResult<DriverAssignmentHistoryResponse>> AssignAsync(
        Guid driverId,
        Guid truckId,
        CancellationToken cancellationToken = default);

    Task<DriverServiceResult<TruckAssignedDriverResponse>> SetTruckDriverAsync(
        Guid truckId,
        Guid? driverId,
        CancellationToken cancellationToken = default);

    Task<DriverServiceResult<DriverAssignmentHistoryResponse>> ReleaseAssignmentAsync(
        Guid assignmentId,
        CancellationToken cancellationToken = default);

    Task<TruckAssignedDriverResponse?> GetTruckAssignedDriverAsync(
        Guid truckId,
        CancellationToken cancellationToken = default);
}
