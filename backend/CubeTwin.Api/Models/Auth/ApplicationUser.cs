using Microsoft.AspNetCore.Identity;

namespace CubeTwin.Api.Models.Auth;

/// <summary>
/// Login account. Email (Identity's Email / NormalizedEmail) is the unique login name.
/// A Driver account links to an existing fleet <see cref="Models.Driver"/> record;
/// registering a fleet driver never creates an account.
/// </summary>
public class ApplicationUser : IdentityUser<Guid>
{
    /// <summary>Linked fleet driver (same type as Driver.Id). Set only for Driver accounts.</summary>
    public Guid? DriverId { get; set; }

    /// <summary>Set only for OperationsStaff accounts.</summary>
    public OperationsDesignation? OperationsDesignation { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>True until the user has set their own password.</summary>
    public bool MustSetPassword { get; set; } = true;

    public DateTimeOffset? LastLoginAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Driver? Driver { get; set; }
}

/// <summary>Identity role (GUID key). Role names are the <see cref="AppRole"/> names.</summary>
public class ApplicationRole : IdentityRole<Guid>
{
    public ApplicationRole() { }

    public ApplicationRole(string roleName) : base(roleName) { }
}
