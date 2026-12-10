using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;

namespace CubeTwin.Api.Services.Auth;

/// <summary>
/// Single place that validates login role / designation / driver-link combinations and maps
/// them to the legacy alert-routing <see cref="UserRole"/>. Dispatcher and ManagementViewer
/// have no login role; they remain valid legacy alert-routing values only.
/// </summary>
public static class LoginRoleMapper
{
    /// <summary>
    /// Returns null when the combination is valid, otherwise a readable error message.
    /// </summary>
    public static string? Validate(AppRole role, OperationsDesignation? designation, Guid? driverId)
    {
        if (!Enum.IsDefined(role))
            return "Login role is not valid.";
        if (designation.HasValue && !Enum.IsDefined(designation.Value))
            return "Operations designation is not valid.";
        if (driverId == Guid.Empty)
            return "Driver id is not valid.";

        switch (role)
        {
            case AppRole.Administrator:
                if (designation.HasValue)
                    return "An Administrator must not have an operations designation.";
                if (driverId.HasValue)
                    return "An Administrator must not be linked to a driver.";
                return null;

            case AppRole.OperationsStaff:
                if (!designation.HasValue)
                    return "An Operations Staff account requires a designation (Supervisor or Operator).";
                if (driverId.HasValue)
                    return "An Operations Staff account must not be linked to a driver.";
                return null;

            case AppRole.Driver:
                if (!driverId.HasValue)
                    return "A Driver account must be linked to a registered fleet driver.";
                if (designation.HasValue)
                    return "A Driver account must not have an operations designation.";
                return null;

            default:
                return "Login role is not valid.";
        }
    }

    public static bool IsValid(AppRole role, OperationsDesignation? designation, Guid? driverId) =>
        Validate(role, designation, driverId) is null;

    /// <summary>
    /// Maps a valid login role combination to the existing UserRole used by alerts and
    /// notifications. Throws ArgumentException for an invalid combination.
    /// </summary>
    public static UserRole ToUserRole(AppRole role, OperationsDesignation? designation)
    {
        return role switch
        {
            AppRole.Administrator when designation is null => UserRole.SystemAdministrator,
            AppRole.OperationsStaff when designation == OperationsDesignation.Supervisor => UserRole.OperationsSupervisor,
            AppRole.OperationsStaff when designation == OperationsDesignation.Operator => UserRole.WarehouseOperator,
            AppRole.Driver when designation is null => UserRole.DeliveryDriver,
            _ => throw new ArgumentException(
                $"Cannot map login role '{role}' with designation '{designation?.ToString() ?? "none"}' to a UserRole.")
        };
    }

    /// <summary>Parses an Identity role name back to <see cref="AppRole"/>.</summary>
    public static bool TryParseRoleName(string? roleName, out AppRole role)
    {
        // Exact, case-sensitive names only. Enum.TryParse would also accept "0", " Driver" or "1,2".
        switch (roleName)
        {
            case nameof(AppRole.Administrator): role = AppRole.Administrator; return true;
            case nameof(AppRole.OperationsStaff): role = AppRole.OperationsStaff; return true;
            case nameof(AppRole.Driver): role = AppRole.Driver; return true;
            default: role = default; return false;
        }
    }
}
