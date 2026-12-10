using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CubeTwin.Api.Services;

public sealed class DriverService : IDriverService
{
    private readonly CubeTwinDbContext _db;
    private readonly UserManager<ApplicationUser>? _users;

    public DriverService(CubeTwinDbContext db, UserManager<ApplicationUser>? users = null)
    {
        _db = db;
        _users = users;
    }

    public async Task<IReadOnlyList<DriverSummaryResponse>> GetAllAsync(
        string? availability = null,
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        var drivers = await _db.Drivers
            .AsNoTracking()
            .OrderBy(d => d.DriverCode)
            .ToListAsync(cancellationToken);

        var activeAssignments = await _db.DriverAssignments
            .AsNoTracking()
            .Where(a => a.IsActive)
            .Include(a => a.Truck)
            .ToListAsync(cancellationToken);

        var assignmentByDriverId = activeAssignments.ToDictionary(a => a.DriverId);

        IEnumerable<DriverSummaryResponse> summaries = drivers.Select(d =>
        {
            assignmentByDriverId.TryGetValue(d.Id, out var activeAssignment);
            return ToSummary(d, activeAssignment);
        });

        if (!string.IsNullOrWhiteSpace(availability))
        {
            var normalizedAvailability = availability.Trim();
            summaries = summaries.Where(s =>
                string.Equals(s.AvailabilityStatus, normalizedAvailability, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            summaries = summaries.Where(s =>
                s.DriverCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                s.FullName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrWhiteSpace(s.PhoneNumber) &&
                 s.PhoneNumber.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                (s.CurrentAssignment is not null &&
                 (s.CurrentAssignment.TruckCode.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                  s.CurrentAssignment.RegistrationNumber.Contains(term, StringComparison.OrdinalIgnoreCase))));
        }

        return summaries.ToList();
    }

    public async Task<DriverDetailResponse?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var driver = await _db.Drivers
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

        if (driver is null)
            return null;

        var history = await _db.DriverAssignments
            .AsNoTracking()
            .Where(a => a.DriverId == id)
            .Include(a => a.Truck)
            .OrderByDescending(a => a.AssignedAtUtc)
            .ToListAsync(cancellationToken);

        var activeAssignment = history.FirstOrDefault(a => a.IsActive);
        var summary = ToSummary(driver, activeAssignment);

        var historyResponses = history.Select(a => new DriverAssignmentHistoryResponse(
            a.Id,
            driver.Id,
            driver.DriverCode,
            driver.FullName,
            a.TruckId,
            a.Truck?.TruckCode ?? "UNKNOWN",
            a.Truck?.RegistrationNumber ?? "UNKNOWN",
            a.AssignedAtUtc,
            a.ReleasedAtUtc,
            a.IsActive)).ToList();

        return new DriverDetailResponse(
            summary.Id,
            summary.DriverCode,
            summary.FullName,
            summary.PhoneNumber,
            summary.HasDrivingLicence,
            MaskLicence(driver.DrivingLicenceNumber),
            summary.LicenceExpiryDate,
            summary.LicenceStatus,
            summary.IsActive,
            summary.AvailabilityStatus,
            summary.CurrentAssignment,
            summary.CreatedAtUtc,
            summary.UpdatedAtUtc,
            historyResponses);
    }

    public async Task<DriverServiceResult<DriverDetailResponse>> CreateAsync(
        CreateDriverRequest request,
        CancellationToken cancellationToken = default)
    {
        var fullName = request.FullName.Trim();
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return DriverServiceResult<DriverDetailResponse>.Fail(Problem(
                StatusCodes.Status400BadRequest,
                "Invalid driver name",
                "Driver full name is required."));
        }

        var phoneNumber = NormalizeOptional(request.PhoneNumber);
        var drivingLicenceNumber = NormalizeOptional(request.DrivingLicenceNumber);

        if (drivingLicenceNumber is not null)
        {
            var licenceExists = await _db.Drivers
                .AsNoTracking()
                .AnyAsync(
                    d => d.DrivingLicenceNumber != null &&
                         d.DrivingLicenceNumber.ToLower() == drivingLicenceNumber.ToLower(),
                    cancellationToken);

            if (licenceExists)
            {
                return DriverServiceResult<DriverDetailResponse>.Fail(Problem(
                    StatusCodes.Status409Conflict,
                    "Duplicate driving licence",
                    "A driver with this driving licence number is already registered."));
            }
        }

        if (phoneNumber is not null)
        {
            var nameAndPhoneExists = await _db.Drivers
                .AsNoTracking()
                .AnyAsync(
                    d => d.FullName.ToLower() == fullName.ToLower() &&
                         d.PhoneNumber == phoneNumber,
                    cancellationToken);

            if (nameAndPhoneExists)
            {
                return DriverServiceResult<DriverDetailResponse>.Fail(Problem(
                    StatusCodes.Status409Conflict,
                    "Duplicate driver",
                    $"Driver '{fullName}' with phone number '{phoneNumber}' is already registered."));
            }
        }

        var now = DateTime.UtcNow;
        var driverCode = await GenerateNextDriverCodeAsync(cancellationToken);

        var driver = new Driver
        {
            Id = Guid.NewGuid(),
            DriverCode = driverCode,
            FullName = fullName,
            PhoneNumber = phoneNumber,
            DrivingLicenceNumber = drivingLicenceNumber,
            LicenceExpiryDate = request.LicenceExpiryDate,
            IsActive = request.IsActive,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _db.Drivers.Add(driver);
        await _db.SaveChangesAsync(cancellationToken);

        var detail = await GetByIdAsync(driver.Id, cancellationToken);
        return DriverServiceResult<DriverDetailResponse>.Ok(detail!);
    }

    public async Task<DriverServiceResult<DriverDetailResponse>> UpdateAsync(
        Guid id,
        UpdateDriverRequest request,
        CancellationToken cancellationToken = default)
    {
        var driver = await _db.Drivers.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return DriverServiceResult<DriverDetailResponse>.Fail(NotFoundProblem("Driver", id));
        }

        var fullName = request.FullName.Trim();
        if (string.IsNullOrWhiteSpace(fullName))
        {
            return DriverServiceResult<DriverDetailResponse>.Fail(Problem(
                StatusCodes.Status400BadRequest,
                "Invalid driver name",
                "Driver full name is required."));
        }

        driver.FullName = fullName;
        driver.PhoneNumber = NormalizeOptional(request.PhoneNumber);
        driver.LicenceExpiryDate = request.LicenceExpiryDate;

        if (request.ClearDrivingLicence)
        {
            driver.DrivingLicenceNumber = null;
        }
        else if (!string.IsNullOrWhiteSpace(request.DrivingLicenceNumber))
        {
            driver.DrivingLicenceNumber = request.DrivingLicenceNumber.Trim();
        }

        driver.UpdatedAtUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);

        var detail = await GetByIdAsync(driver.Id, cancellationToken);
        return DriverServiceResult<DriverDetailResponse>.Ok(detail!);
    }

    public async Task<DriverServiceResult<DriverSummaryResponse>> ActivateAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var driver = await _db.Drivers.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return DriverServiceResult<DriverSummaryResponse>.Fail(NotFoundProblem("Driver", id));
        }

        if (!driver.IsActive)
        {
            driver.IsActive = true;
            driver.UpdatedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);
        }

        var activeAssignment = await _db.DriverAssignments
            .AsNoTracking()
            .Include(a => a.Truck)
            .FirstOrDefaultAsync(a => a.DriverId == id && a.IsActive, cancellationToken);

        return DriverServiceResult<DriverSummaryResponse>.Ok(ToSummary(driver, activeAssignment));
    }

    public async Task<DriverServiceResult<DriverSummaryResponse>> DeactivateAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var ownsTransaction = _db.Database.IsRelational() && _db.Database.CurrentTransaction is null;
        await using var transaction = ownsTransaction
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        if (_db.Database.IsRelational())
        {
            // Lock the driver row before checking active assignments to serialize with
            // AssignAsync and SetTruckDriverAsync (both acquire drivers before trucks).
            await _db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM drivers WHERE \"Id\" = {0} FOR UPDATE",
                new object[] { id },
                cancellationToken);
        }

        var driver = await _db.Drivers.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (driver is null)
        {
            return DriverServiceResult<DriverSummaryResponse>.Fail(NotFoundProblem("Driver", id));
        }

        var activeAssignment = await _db.DriverAssignments
            .AsNoTracking()
            .Include(a => a.Truck)
            .FirstOrDefaultAsync(a => a.DriverId == id && a.IsActive, cancellationToken);

        if (activeAssignment is not null)
        {
            return DriverServiceResult<DriverSummaryResponse>.Fail(Problem(
                StatusCodes.Status409Conflict,
                "Driver has an active truck assignment",
                $"Driver '{driver.DriverCode}' is currently assigned to truck '{activeAssignment.Truck?.TruckCode ?? activeAssignment.TruckId.ToString()}'. Release the assignment before deactivating."));
        }

        if (driver.IsActive)
        {
            driver.IsActive = false;
            driver.UpdatedAtUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            // Rotate the linked login account's SecurityStamp (if one exists) so active sessions
            // are invalidated immediately. Do not delete the account or touch unrelated users.
            var linkedUser = await _db.Users
                .FirstOrDefaultAsync(u => u.DriverId == id, cancellationToken);

            if (linkedUser is not null)
            {
                if (_users is not null)
                {
                    var stampResult = await _users.UpdateSecurityStampAsync(linkedUser);
                    if (!stampResult.Succeeded)
                    {
                        return DriverServiceResult<DriverSummaryResponse>.Fail(Problem(
                            StatusCodes.Status500InternalServerError,
                            "Driver deactivation failed",
                            "Could not invalidate the linked login session. Driver deactivation was rolled back."));
                    }
                }
                else
                {
                    linkedUser.SecurityStamp = Guid.NewGuid().ToString("N");
                    linkedUser.ConcurrencyStamp = Guid.NewGuid().ToString();
                    await _db.SaveChangesAsync(cancellationToken);
                }
            }
        }

        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        return DriverServiceResult<DriverSummaryResponse>.Ok(ToSummary(driver, null));
    }

    public async Task<IReadOnlyList<DriverAssignmentHistoryResponse>> GetAssignmentHistoryAsync(
        Guid? driverId = null,
        Guid? truckId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _db.DriverAssignments
            .AsNoTracking()
            .Include(a => a.Driver)
            .Include(a => a.Truck)
            .AsQueryable();

        if (driverId.HasValue)
            query = query.Where(a => a.DriverId == driverId.Value);

        if (truckId.HasValue)
            query = query.Where(a => a.TruckId == truckId.Value);

        var rows = await query
            .OrderByDescending(a => a.IsActive)
            .ThenByDescending(a => a.AssignedAtUtc)
            .ToListAsync(cancellationToken);

        return rows.Select(ToHistoryResponse).ToList();
    }

    public async Task<DriverServiceResult<DriverAssignmentHistoryResponse>> AssignAsync(
        Guid driverId,
        Guid truckId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        if (_db.Database.IsRelational())
        {
            await _db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM drivers WHERE \"Id\" = {0} FOR UPDATE",
                new object[] { driverId },
                cancellationToken);
            await _db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM trucks WHERE \"Id\" = {0} FOR UPDATE",
                new object[] { truckId },
                cancellationToken);
        }

        var driver = await _db.Drivers.FirstOrDefaultAsync(d => d.Id == driverId, cancellationToken);
        if (driver is null)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<DriverAssignmentHistoryResponse>.Fail(NotFoundProblem("Driver", driverId));
        }

        var truck = await _db.Trucks.FirstOrDefaultAsync(t => t.Id == truckId, cancellationToken);
        if (truck is null)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<DriverAssignmentHistoryResponse>.Fail(NotFoundProblem("Truck", truckId));
        }

        var eligibilityError = ValidateDriverEligibility(driver);
        if (eligibilityError is not null)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<DriverAssignmentHistoryResponse>.Fail(eligibilityError);
        }

        var existingDriverAssignment = await _db.DriverAssignments
            .Include(a => a.Truck)
            .FirstOrDefaultAsync(a => a.DriverId == driverId && a.IsActive, cancellationToken);

        if (existingDriverAssignment is not null)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<DriverAssignmentHistoryResponse>.Fail(Problem(
                StatusCodes.Status409Conflict,
                "Driver already assigned",
                $"Driver '{driver.DriverCode}' is already assigned to truck '{existingDriverAssignment.Truck?.TruckCode ?? existingDriverAssignment.TruckId.ToString()}'."));
        }

        var existingTruckAssignment = await _db.DriverAssignments
            .Include(a => a.Driver)
            .FirstOrDefaultAsync(a => a.TruckId == truckId && a.IsActive, cancellationToken);

        if (existingTruckAssignment is not null)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<DriverAssignmentHistoryResponse>.Fail(Problem(
                StatusCodes.Status409Conflict,
                "Truck already has an assigned driver",
                $"Truck '{truck.TruckCode}' already has driver '{existingTruckAssignment.Driver?.DriverCode ?? existingTruckAssignment.DriverId.ToString()}' assigned."));
        }

        var now = DateTime.UtcNow;
        var assignment = new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driverId,
            TruckId = truckId,
            AssignedAtUtc = now,
            ReleasedAtUtc = null,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        _db.DriverAssignments.Add(assignment);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<DriverAssignmentHistoryResponse>.Fail(Problem(
                StatusCodes.Status409Conflict,
                "Active assignment conflict",
                "Either the selected driver or truck already has an active assignment."));
        }

        assignment.Driver = driver;
        assignment.Truck = truck;
        return DriverServiceResult<DriverAssignmentHistoryResponse>.Ok(ToHistoryResponse(assignment));
    }

    public async Task<DriverServiceResult<TruckAssignedDriverResponse>> SetTruckDriverAsync(
        Guid truckId,
        Guid? driverId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = _db.Database.IsRelational()
            ? await _db.Database.BeginTransactionAsync(cancellationToken)
            : null;

        if (_db.Database.IsRelational())
        {
            // Acquire row locks in the same canonical order as AssignAsync (drivers -> trucks)
            // to prevent AB-BA deadlocks under concurrent assignment operations.
            if (driverId.HasValue)
            {
                await _db.Database.ExecuteSqlRawAsync(
                    "SELECT 1 FROM drivers WHERE \"Id\" = {0} FOR UPDATE",
                    new object[] { driverId.Value },
                    cancellationToken);
            }
            await _db.Database.ExecuteSqlRawAsync(
                "SELECT 1 FROM trucks WHERE \"Id\" = {0} FOR UPDATE",
                new object[] { truckId },
                cancellationToken);
        }

        var truck = await _db.Trucks.FirstOrDefaultAsync(t => t.Id == truckId, cancellationToken);
        if (truck is null)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<TruckAssignedDriverResponse>.Fail(NotFoundProblem("Truck", truckId));
        }

        var currentTruckAssignment = await _db.DriverAssignments
            .Include(a => a.Driver)
            .FirstOrDefaultAsync(a => a.TruckId == truckId && a.IsActive, cancellationToken);

        var now = DateTime.UtcNow;

        // Unassigning the truck's current driver.
        if (!driverId.HasValue)
        {
            if (currentTruckAssignment is not null)
            {
                currentTruckAssignment.IsActive = false;
                currentTruckAssignment.ReleasedAtUtc = now;
                currentTruckAssignment.UpdatedAtUtc = now;
                await _db.SaveChangesAsync(cancellationToken);
            }

            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return DriverServiceResult<TruckAssignedDriverResponse>.Ok(new TruckAssignedDriverResponse(
                truck.Id,
                truck.TruckCode,
                false,
                null,
                null,
                null,
                null,
                null,
                null,
                null));
        }

        // Idempotent no-op if already assigned to the same driver.
        if (currentTruckAssignment is not null && currentTruckAssignment.DriverId == driverId.Value)
        {
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return DriverServiceResult<TruckAssignedDriverResponse>.Ok(ToTruckDriverResponse(truck, currentTruckAssignment));
        }

        var driver = await _db.Drivers.FirstOrDefaultAsync(d => d.Id == driverId.Value, cancellationToken);
        if (driver is null)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<TruckAssignedDriverResponse>.Fail(NotFoundProblem("Driver", driverId.Value));
        }

        var eligibilityError = ValidateDriverEligibility(driver);
        if (eligibilityError is not null)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<TruckAssignedDriverResponse>.Fail(eligibilityError);
        }

        var existingDriverAssignment = await _db.DriverAssignments
            .Include(a => a.Truck)
            .FirstOrDefaultAsync(a => a.DriverId == driverId.Value && a.IsActive, cancellationToken);

        if (existingDriverAssignment is not null)
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<TruckAssignedDriverResponse>.Fail(Problem(
                StatusCodes.Status409Conflict,
                "Driver already assigned",
                $"Driver '{driver.DriverCode}' is already assigned to truck '{existingDriverAssignment.Truck?.TruckCode ?? existingDriverAssignment.TruckId.ToString()}'."));
        }

        // Release previous active driver on this truck (preserving history) before creating the new one.
        if (currentTruckAssignment is not null)
        {
            currentTruckAssignment.IsActive = false;
            currentTruckAssignment.ReleasedAtUtc = now;
            currentTruckAssignment.UpdatedAtUtc = now;
            await _db.SaveChangesAsync(cancellationToken);
        }

        var nextAssignment = new DriverAssignment
        {
            Id = Guid.NewGuid(),
            DriverId = driver.Id,
            TruckId = truck.Id,
            AssignedAtUtc = now,
            ReleasedAtUtc = null,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        _db.DriverAssignments.Add(nextAssignment);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return DriverServiceResult<TruckAssignedDriverResponse>.Fail(Problem(
                StatusCodes.Status409Conflict,
                "Active assignment conflict",
                "Either the selected driver or truck already has an active assignment."));
        }

        nextAssignment.Driver = driver;
        return DriverServiceResult<TruckAssignedDriverResponse>.Ok(ToTruckDriverResponse(truck, nextAssignment));
    }

    public async Task<DriverServiceResult<DriverAssignmentHistoryResponse>> ReleaseAssignmentAsync(
        Guid assignmentId,
        CancellationToken cancellationToken = default)
    {
        var assignment = await _db.DriverAssignments
            .Include(a => a.Driver)
            .Include(a => a.Truck)
            .FirstOrDefaultAsync(a => a.Id == assignmentId, cancellationToken);

        if (assignment is null)
        {
            return DriverServiceResult<DriverAssignmentHistoryResponse>.Fail(NotFoundProblem("DriverAssignment", assignmentId));
        }

        if (!assignment.IsActive)
        {
            return DriverServiceResult<DriverAssignmentHistoryResponse>.Fail(Problem(
                StatusCodes.Status409Conflict,
                "Assignment already released",
                "This driver assignment has already been released."));
        }

        var now = DateTime.UtcNow;
        assignment.IsActive = false;
        assignment.ReleasedAtUtc = now;
        assignment.UpdatedAtUtc = now;

        await _db.SaveChangesAsync(cancellationToken);
        return DriverServiceResult<DriverAssignmentHistoryResponse>.Ok(ToHistoryResponse(assignment));
    }

    public async Task<TruckAssignedDriverResponse?> GetTruckAssignedDriverAsync(
        Guid truckId,
        CancellationToken cancellationToken = default)
    {
        var truck = await _db.Trucks
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == truckId, cancellationToken);

        if (truck is null)
            return null;

        var activeAssignment = await _db.DriverAssignments
            .AsNoTracking()
            .Include(a => a.Driver)
            .FirstOrDefaultAsync(a => a.TruckId == truckId && a.IsActive, cancellationToken);

        return ToTruckDriverResponse(truck, activeAssignment);
    }

    private async Task<string> GenerateNextDriverCodeAsync(CancellationToken cancellationToken)
    {
        var existingCodes = await _db.Drivers
            .AsNoTracking()
            .Where(d => d.DriverCode.StartsWith("DRV-"))
            .Select(d => d.DriverCode)
            .ToListAsync(cancellationToken);

        var maxNum = 0;
        foreach (var code in existingCodes)
        {
            if (code.Length > 4 && int.TryParse(code[4..], out var num) && num > maxNum)
            {
                maxNum = num;
            }
        }

        return $"DRV-{maxNum + 1:D4}";
    }

    private static ProblemDetails? ValidateDriverEligibility(Driver driver)
    {
        if (!driver.IsActive)
        {
            return Problem(
                StatusCodes.Status409Conflict,
                "Inactive driver cannot be assigned",
                $"Driver '{driver.DriverCode}' is inactive. Activate the driver before assigning a truck.");
        }

        if (ComputeLicenceStatus(driver.LicenceExpiryDate) == DriverLicenceStatus.Expired)
        {
            return Problem(
                StatusCodes.Status409Conflict,
                "Driver licence expired",
                $"Driver '{driver.DriverCode}' has an expired driving licence and cannot be assigned.");
        }

        return null;
    }

    private static DriverSummaryResponse ToSummary(Driver driver, DriverAssignment? activeAssignment)
    {
        var availability = !driver.IsActive
            ? DriverAvailabilityStatus.Inactive
            : activeAssignment is not null
                ? DriverAvailabilityStatus.Assigned
                : DriverAvailabilityStatus.Available;

        DriverAssignedTruckInfo? currentAssignment = activeAssignment is null
            ? null
            : new DriverAssignedTruckInfo(
                activeAssignment.Id,
                activeAssignment.TruckId,
                activeAssignment.Truck?.TruckCode ?? "UNKNOWN",
                activeAssignment.Truck?.RegistrationNumber ?? "UNKNOWN",
                activeAssignment.Truck?.TruckType ?? string.Empty,
                activeAssignment.AssignedAtUtc);

        return new DriverSummaryResponse(
            driver.Id,
            driver.DriverCode,
            driver.FullName,
            driver.PhoneNumber,
            !string.IsNullOrWhiteSpace(driver.DrivingLicenceNumber),
            driver.LicenceExpiryDate,
            ComputeLicenceStatus(driver.LicenceExpiryDate),
            driver.IsActive,
            availability,
            currentAssignment,
            driver.CreatedAtUtc,
            driver.UpdatedAtUtc);
    }

    private static DriverAssignmentHistoryResponse ToHistoryResponse(DriverAssignment assignment) =>
        new(
            assignment.Id,
            assignment.DriverId,
            assignment.Driver?.DriverCode ?? "UNKNOWN",
            assignment.Driver?.FullName ?? "Unknown Driver",
            assignment.TruckId,
            assignment.Truck?.TruckCode ?? "UNKNOWN",
            assignment.Truck?.RegistrationNumber ?? "UNKNOWN",
            assignment.AssignedAtUtc,
            assignment.ReleasedAtUtc,
            assignment.IsActive);

    private static TruckAssignedDriverResponse ToTruckDriverResponse(Truck truck, DriverAssignment? activeAssignment)
    {
        if (activeAssignment is null || activeAssignment.Driver is null)
        {
            return new TruckAssignedDriverResponse(
                truck.Id,
                truck.TruckCode,
                false,
                null,
                null,
                null,
                null,
                null,
                null,
                null);
        }

        return new TruckAssignedDriverResponse(
            truck.Id,
            truck.TruckCode,
            true,
            activeAssignment.Id,
            activeAssignment.Driver.Id,
            activeAssignment.Driver.DriverCode,
            activeAssignment.Driver.FullName,
            activeAssignment.Driver.PhoneNumber,
            ComputeLicenceStatus(activeAssignment.Driver.LicenceExpiryDate),
            activeAssignment.AssignedAtUtc);
    }

    public static string ComputeLicenceStatus(DateOnly? expiryDate)
    {
        if (!expiryDate.HasValue)
            return DriverLicenceStatus.NotProvided;

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (expiryDate.Value < today)
            return DriverLicenceStatus.Expired;
        if (expiryDate.Value <= today.AddDays(30))
            return DriverLicenceStatus.ExpiringSoon;

        return DriverLicenceStatus.Valid;
    }

    private static string? MaskLicence(string? rawLicence)
    {
        if (string.IsNullOrWhiteSpace(rawLicence))
            return null;

        var trimmed = rawLicence.Trim();
        if (trimmed.Length <= 4)
            return new string('*', trimmed.Length);

        return new string('*', trimmed.Length - 4) + trimmed[^4..];
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsUniqueConstraintViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static ProblemDetails NotFoundProblem(string entity, Guid id) =>
        Problem(StatusCodes.Status404NotFound, $"{entity} not found", $"No {entity} with id '{id}' exists.");

    private static ProblemDetails Problem(int status, string title, string detail) =>
        new()
        {
            Status = status,
            Title = title,
            Detail = detail
        };
}
