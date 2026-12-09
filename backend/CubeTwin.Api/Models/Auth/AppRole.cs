namespace CubeTwin.Api.Models.Auth;

/// <summary>
/// Login roles. Exactly one per account. These are NOT the legacy alert-routing
/// <see cref="UserRole"/> values; use <see cref="Services.Auth.LoginRoleMapper"/> to convert.
/// The enum names are also the Identity role names stored in the roles table.
/// </summary>
public enum AppRole
{
    Administrator,
    OperationsStaff,
    Driver
}

/// <summary>
/// Designation of an OperationsStaff account. A designation is not a login role.
/// </summary>
public enum OperationsDesignation
{
    Supervisor,
    Operator
}
