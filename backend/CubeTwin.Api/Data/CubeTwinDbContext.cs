using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;

namespace CubeTwin.Api.Data;

public class CubeTwinDbContext
    : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>
{
    public CubeTwinDbContext(DbContextOptions<CubeTwinDbContext> options) : base(options)
    {
    }

    public DbSet<Parcel> Parcels => Set<Parcel>();
    public DbSet<Truck> Trucks => Set<Truck>();
    public DbSet<Models.Route> Routes => Set<Models.Route>();
    public DbSet<RouteStop> RouteStops => Set<RouteStop>();
    public DbSet<RouteStopParcel> RouteStopParcels => Set<RouteStopParcel>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<AlertRoleRecipient> AlertRoleRecipients => Set<AlertRoleRecipient>();
    public DbSet<AlertActivityHistory> AlertActivityHistory => Set<AlertActivityHistory>();
    public DbSet<AlertNotification> AlertNotifications => Set<AlertNotification>();
    public DbSet<AlertNotificationRead> AlertNotificationReads => Set<AlertNotificationRead>();
    public DbSet<LoadingPlan> LoadingPlans => Set<LoadingPlan>();
    public DbSet<LoadingPlanItem> LoadingPlanItems => Set<LoadingPlanItem>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<DriverAssignment> DriverAssignments => Set<DriverAssignment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Identity tables (users, roles, ...). Must run first; existing entity configuration follows unchanged.
        base.OnModelCreating(modelBuilder);
        ConfigureIdentity(modelBuilder);

        modelBuilder.Entity<Truck>(entity =>
        {
            entity.ToTable("trucks", t =>
            {
                t.HasCheckConstraint("CK_trucks_Length_Positive", "\"Length\" > 0");
                t.HasCheckConstraint("CK_trucks_Width_Positive", "\"Width\" > 0");
                t.HasCheckConstraint("CK_trucks_Height_Positive", "\"Height\" > 0");
                t.HasCheckConstraint("CK_trucks_MaxWeightCapacity_Positive", "\"MaxWeightCapacity\" > 0");
            });
            entity.HasKey(t => t.Id);

            entity.Property(t => t.TruckCode).IsRequired().HasMaxLength(20);
            // Alternate key = unique, and lets parcels reference a truck by its code.
            entity.HasAlternateKey(t => t.TruckCode);

            entity.Property(t => t.RegistrationNumber).IsRequired().HasMaxLength(30);
            entity.HasIndex(t => t.RegistrationNumber).IsUnique();

            entity.Property(t => t.TruckType).IsRequired().HasMaxLength(50);

            entity.Property(t => t.Length).HasPrecision(6, 2);
            entity.Property(t => t.Width).HasPrecision(6, 2);
            entity.Property(t => t.Height).HasPrecision(6, 2);
            entity.Property(t => t.MaxWeightCapacity).HasPrecision(10, 2);

            entity.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
        });

        modelBuilder.Entity<Parcel>(entity =>
        {
            entity.ToTable("parcels");
            entity.HasKey(p => p.Id);

            entity.Property(p => p.TrackingNumber).IsRequired().HasMaxLength(50);
            entity.HasIndex(p => p.TrackingNumber).IsUnique();

            entity.Property(p => p.Destination).IsRequired().HasMaxLength(200);

            entity.Property(p => p.Length).HasPrecision(10, 4);
            entity.Property(p => p.Width).HasPrecision(10, 4);
            entity.Property(p => p.Height).HasPrecision(10, 4);
            entity.Property(p => p.Weight).HasPrecision(10, 2);

            entity.Property(p => p.Name).HasMaxLength(150);
            entity.Property(p => p.Category).HasMaxLength(100);
            entity.Property(p => p.Description).HasMaxLength(500);
            entity.Property(p => p.VolumeCm3).HasPrecision(14, 2).HasDefaultValue(0m);
            entity.Property(p => p.VolumeM3).HasPrecision(12, 6).HasDefaultValue(0m);
            entity.Property(p => p.RegistrationMethod)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(RegistrationMethod.MANUAL)
                .HasSentinel((RegistrationMethod)(-1));
            entity.Property(p => p.MeasurementStatus)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(MeasurementStatus.MANUAL)
                .HasSentinel((MeasurementStatus)(-1));
            entity.Property(p => p.ImageReference).HasMaxLength(500);
            entity.Property(p => p.SecondaryImageReference).HasMaxLength(500);
            entity.Property(p => p.ConfidenceScore).HasPrecision(5, 4);
            entity.Property(p => p.CreatedAtUtc).HasDefaultValueSql("NOW()");
            entity.Property(p => p.UpdatedAtUtc).HasDefaultValueSql("NOW()");

            // Stored as text ("Received", "Loaded", ...) so it matches the frontend.
            entity.Property(p => p.Status).HasConversion<string>().HasMaxLength(20);

            entity.Property(p => p.TruckId).HasMaxLength(20);

            // A truck has many parcels; a parcel has zero or one truck.
            // Parcel.TruckId (existing column) references Truck.TruckCode.
            // Restrict = a truck cannot be deleted while parcels are assigned to it.
            entity.HasOne(p => p.Truck)
                .WithMany(t => t.Parcels)
                .HasForeignKey(p => p.TruckId)
                .HasPrincipalKey(t => t.TruckCode)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Models.Route>(entity =>
        {
            entity.ToTable("routes");
            entity.HasKey(r => r.Id);

            entity.Property(r => r.RouteCode).IsRequired().HasMaxLength(20);
            entity.HasIndex(r => r.RouteCode).IsUnique();

            entity.Property(r => r.RouteName).IsRequired().HasMaxLength(100);
            entity.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);

            entity.HasIndex(r => r.TruckId);
            entity.HasOne(r => r.Truck)
                .WithMany()
                .HasForeignKey(r => r.TruckId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RouteStop>(entity =>
        {
            entity.ToTable("route_stops", t =>
            {
                t.HasCheckConstraint("CK_route_stops_SequenceNumber_Positive", "\"SequenceNumber\" >= 1");
            });
            entity.HasKey(s => s.Id);

            entity.Property(s => s.StopName).IsRequired().HasMaxLength(100);
            entity.Property(s => s.Destination).IsRequired().HasMaxLength(200);
            entity.Property(s => s.Address).HasMaxLength(300);
            entity.Property(s => s.Status).HasConversion<string>().HasMaxLength(20);

            entity.HasIndex(s => new { s.RouteId, s.SequenceNumber }).IsUnique();
            entity.HasOne(s => s.Route)
                .WithMany(r => r.Stops)
                .HasForeignKey(s => s.RouteId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RouteStopParcel>(entity =>
        {
            entity.ToTable("route_stop_parcels");
            entity.HasKey(sp => sp.Id);

            entity.HasIndex(sp => new { sp.RouteStopId, sp.ParcelId }).IsUnique();
            entity.HasIndex(sp => sp.ParcelId);

            entity.HasOne(sp => sp.RouteStop)
                .WithMany(s => s.StopParcels)
                .HasForeignKey(sp => sp.RouteStopId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(sp => sp.Parcel)
                .WithMany()
                .HasForeignKey(sp => sp.ParcelId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Alert>(entity =>
        {
            entity.ToTable("alerts");
            entity.HasKey(a => a.Id);

            entity.Property(a => a.AlertCode).IsRequired().HasMaxLength(30);
            entity.HasIndex(a => a.AlertCode).IsUnique();

            entity.Property(a => a.Category).HasConversion<string>().HasMaxLength(20);
            entity.Property(a => a.AlertType).HasConversion<string>().HasMaxLength(60);
            entity.Property(a => a.Severity).HasConversion<string>().HasMaxLength(20);
            entity.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);

            entity.Property(a => a.Title).IsRequired().HasMaxLength(150);
            entity.Property(a => a.Message).IsRequired().HasMaxLength(1000);
            entity.Property(a => a.DedupeKey).HasMaxLength(200);

            // Prevent duplicate active alerts for the same issue; Resolved/Dismissed alerts do not block new ones.
            entity.HasIndex(a => a.DedupeKey)
                .IsUnique()
                .HasDatabaseName("IX_alerts_DedupeKey_Active")
                .HasFilter("\"DedupeKey\" IS NOT NULL AND \"Status\" IN ('New', 'Acknowledged', 'Assigned', 'InProgress')");

            entity.HasIndex(a => new { a.Status, a.Severity, a.CreatedAt });
            entity.HasIndex(a => a.Category);

            entity.Property(a => a.ParcelTrackingNumberSnapshot).HasMaxLength(50);
            entity.Property(a => a.TruckCodeSnapshot).HasMaxLength(20);
            entity.Property(a => a.RouteCodeSnapshot).HasMaxLength(20);
            entity.Property(a => a.RouteStopNameSnapshot).HasMaxLength(100);

            entity.Property(a => a.AssignedToRole).HasConversion<string>().HasMaxLength(30);
            entity.Property(a => a.AssignedToDisplayName).HasMaxLength(100);
            entity.Property(a => a.CreatedByRole).HasConversion<string>().HasMaxLength(30);
            entity.Property(a => a.AcknowledgedByRole).HasConversion<string>().HasMaxLength(30);
            entity.Property(a => a.ResolvedByRole).HasConversion<string>().HasMaxLength(30);
            entity.Property(a => a.ResolutionNotes).HasMaxLength(1000);
            entity.Property(a => a.DismissedByRole).HasConversion<string>().HasMaxLength(30);
            entity.Property(a => a.DismissalReason).HasMaxLength(1000);

            // Optional operational references use SetNull so deleting an operational record preserves alert history.
            entity.HasOne(a => a.Parcel)
                .WithMany()
                .HasForeignKey(a => a.ParcelId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(a => a.Truck)
                .WithMany()
                .HasForeignKey(a => a.TruckId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(a => a.Route)
                .WithMany()
                .HasForeignKey(a => a.RouteId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(a => a.RouteStop)
                .WithMany()
                .HasForeignKey(a => a.RouteStopId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<AlertRoleRecipient>(entity =>
        {
            entity.ToTable("alert_role_recipients");
            entity.HasKey(r => r.Id);

            entity.Property(r => r.Role).HasConversion<string>().HasMaxLength(30);
            entity.HasIndex(r => new { r.AlertId, r.Role }).IsUnique();
            entity.HasIndex(r => r.Role);

            entity.HasOne(r => r.Alert)
                .WithMany(a => a.RoleRecipients)
                .HasForeignKey(r => r.AlertId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AlertActivityHistory>(entity =>
        {
            entity.ToTable("alert_activity_history");
            entity.HasKey(h => h.Id);

            entity.Property(h => h.Action).HasConversion<string>().HasMaxLength(30);
            entity.Property(h => h.FromStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(h => h.ToStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(h => h.ActorRole).HasConversion<string>().HasMaxLength(30);
            entity.Property(h => h.ActorDisplayName).HasMaxLength(100);
            entity.Property(h => h.TargetRole).HasConversion<string>().HasMaxLength(30);
            entity.Property(h => h.Notes).HasMaxLength(1000);

            entity.HasIndex(h => new { h.AlertId, h.CreatedAt });

            entity.HasOne(h => h.Alert)
                .WithMany(a => a.ActivityHistory)
                .HasForeignKey(h => h.AlertId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AlertNotification>(entity =>
        {
            entity.ToTable("alert_notifications");
            entity.HasKey(n => n.Id);

            entity.Property(n => n.RecipientRole).HasConversion<string>().HasMaxLength(30);
            entity.Property(n => n.Title).IsRequired().HasMaxLength(150);
            entity.Property(n => n.Message).IsRequired().HasMaxLength(1000);

            entity.HasIndex(n => new { n.RecipientRole, n.IsRead, n.CreatedAt });
            entity.HasIndex(n => n.AlertId);

            entity.HasOne(n => n.Alert)
                .WithMany(a => a.Notifications)
                .HasForeignKey(n => n.AlertId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AlertNotificationRead>(entity =>
        {
            entity.ToTable("alert_notification_reads");
            entity.HasKey(r => new { r.AlertNotificationId, r.UserId });

            entity.Property(r => r.ReadAt).HasDefaultValueSql("NOW()");
            entity.HasIndex(r => r.UserId);

            entity.HasOne(r => r.AlertNotification)
                .WithMany()
                .HasForeignKey(r => r.AlertNotificationId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<LoadingPlan>(entity =>
        {
            entity.ToTable("loading_plans");
            entity.HasKey(lp => lp.Id);

            entity.Property(lp => lp.PlanCode).IsRequired().HasMaxLength(30);
            entity.HasIndex(lp => lp.PlanCode).IsUnique();

            entity.Property(lp => lp.Status)
                .HasConversion<string>()
                .HasMaxLength(20)
                .HasDefaultValue(LoadingPlanStatus.Draft)
                .HasSentinel((LoadingPlanStatus)(-1));

            entity.Property(lp => lp.TotalWeightKg).HasPrecision(10, 2);
            entity.Property(lp => lp.MaxWeightCapacityKg).HasPrecision(10, 2);
            entity.Property(lp => lp.UsedVolumeM3).HasPrecision(12, 6);
            entity.Property(lp => lp.TruckVolumeM3).HasPrecision(12, 6);
            entity.Property(lp => lp.VolumeUtilizationPct).HasPrecision(5, 2);
            entity.Property(lp => lp.WeightUtilizationPct).HasPrecision(5, 2);
            entity.Property(lp => lp.CreatedAtUtc).HasDefaultValueSql("NOW()");
            entity.Property(lp => lp.UpdatedAtUtc).HasDefaultValueSql("NOW()");

            entity.HasIndex(lp => lp.RouteId);

            entity.HasOne(lp => lp.Truck)
                .WithMany()
                .HasForeignKey(lp => lp.TruckId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(lp => lp.Route)
                .WithMany()
                .HasForeignKey(lp => lp.RouteId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<LoadingPlanItem>(entity =>
        {
            entity.ToTable("loading_plan_items");
            entity.HasKey(i => i.Id);

            entity.HasIndex(i => new { i.LoadingPlanId, i.ParcelId }).IsUnique();

            entity.Property(i => i.RouteStopName).HasMaxLength(100);
            entity.Property(i => i.UnplacedReason).HasMaxLength(100);
            entity.Property(i => i.PositionXM).HasPrecision(12, 5);
            entity.Property(i => i.PositionYM).HasPrecision(12, 5);
            entity.Property(i => i.PositionZM).HasPrecision(12, 5);
            entity.Property(i => i.OrientedLengthM).HasPrecision(12, 5);
            entity.Property(i => i.OrientedWidthM).HasPrecision(12, 5);
            entity.Property(i => i.OrientedHeightM).HasPrecision(12, 5);

            entity.HasOne(i => i.LoadingPlan)
                .WithMany(lp => lp.Items)
                .HasForeignKey(i => i.LoadingPlanId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(i => i.Parcel)
                .WithMany()
                .HasForeignKey(i => i.ParcelId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Driver>(entity =>
        {
            entity.ToTable("drivers");
            entity.HasKey(d => d.Id);

            entity.Property(d => d.DriverCode).IsRequired().HasMaxLength(20);
            entity.Property(d => d.FullName).IsRequired().HasMaxLength(120);
            entity.Property(d => d.PhoneNumber).HasMaxLength(32);
            entity.Property(d => d.DrivingLicenceNumber).HasMaxLength(64);
            // ValueGeneratedNever forces EF Core to always emit IsActive on INSERT so an explicit
            // false is never omitted and silently replaced by the PostgreSQL DEFAULT true.
            entity.Property(d => d.IsActive).HasDefaultValue(true).ValueGeneratedNever();
            entity.Property(d => d.CreatedAtUtc).HasDefaultValueSql("NOW()");
            entity.Property(d => d.UpdatedAtUtc).HasDefaultValueSql("NOW()");

            entity.HasIndex(d => d.DriverCode).IsUnique();
            entity.HasIndex(d => d.IsActive);
        });

        modelBuilder.Entity<DriverAssignment>(entity =>
        {
            entity.ToTable("driver_assignments");
            entity.HasKey(a => a.Id);

            entity.Property(a => a.AssignedAtUtc).HasDefaultValueSql("NOW()");
            entity.Property(a => a.IsActive).HasDefaultValue(true);
            entity.Property(a => a.CreatedAtUtc).HasDefaultValueSql("NOW()");
            entity.Property(a => a.UpdatedAtUtc).HasDefaultValueSql("NOW()");

            entity.HasIndex(a => a.DriverId)
                .IsUnique()
                .HasFilter("\"IsActive\" = true")
                .HasDatabaseName("IX_driver_assignments_ActiveDriverId");

            entity.HasIndex(a => a.TruckId)
                .IsUnique()
                .HasFilter("\"IsActive\" = true")
                .HasDatabaseName("IX_driver_assignments_ActiveTruckId");

            entity.HasIndex(a => a.AssignedAtUtc);

            entity.HasOne(a => a.Driver)
                .WithMany(d => d.Assignments)
                .HasForeignKey(a => a.DriverId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasOne(a => a.Truck)
                .WithMany()
                .HasForeignKey(a => a.TruckId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    // Identity tables follow the project's lower-case snake_case table naming.
    // Only new tables are configured here; no existing entity is touched.
    private static void ConfigureIdentity(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApplicationRole>().ToTable("roles");
        modelBuilder.Entity<IdentityUserRole<Guid>>(entity =>
        {
            entity.ToTable("user_roles");

            // Exactly one login role per account, enforced by the database.
            entity.HasIndex(r => r.UserId)
                .IsUnique()
                .HasDatabaseName("UX_user_roles_UserId");
        });
        modelBuilder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        modelBuilder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        modelBuilder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        modelBuilder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");

        modelBuilder.Entity<ApplicationUser>(entity =>
        {
            entity.ToTable("users", t =>
            {
                // Only the two supported designations may be stored.
                t.HasCheckConstraint(
                    "CK_users_OperationsDesignation_Valid",
                    "\"OperationsDesignation\" IS NULL OR \"OperationsDesignation\" IN ('Supervisor', 'Operator')");

                // Email is the login name: username/email and their normalized forms must agree.
                t.HasCheckConstraint(
                    "CK_users_Email_Is_UserName",
                    "\"UserName\" = \"Email\" AND \"NormalizedUserName\" = \"NormalizedEmail\"");

                // A login is either linked to a driver or has an operations designation, never both.
                t.HasCheckConstraint(
                    "CK_users_Driver_Or_Designation",
                    "\"DriverId\" IS NULL OR \"OperationsDesignation\" IS NULL");
            });

            entity.Property(u => u.OperationsDesignation).HasConversion<string>().HasMaxLength(20);
            // IsActive / MustSetPassword deliberately have NO database default. With a store default,
            // EF Core treats the CLR default (false) as "unset" and omits it from the INSERT, so an
            // explicit false would silently become true. The C# initializers supply the defaults.
            entity.Property(u => u.IsActive).IsRequired();

            // Every login account has an email, which is also its username.
            entity.Property(u => u.Email).IsRequired();
            entity.Property(u => u.NormalizedEmail).IsRequired();
            entity.Property(u => u.UserName).IsRequired();
            entity.Property(u => u.NormalizedUserName).IsRequired();
            entity.Property(u => u.MustSetPassword).IsRequired();
            entity.Property(u => u.CreatedAt).HasDefaultValueSql("NOW()");

            // Unique normalized email (Identity's default EmailIndex is not unique).
            entity.HasIndex(u => u.NormalizedEmail)
                .HasDatabaseName("EmailIndex")
                .IsUnique();

            // A fleet driver can be linked to at most one login. Nulls are allowed many times.
            entity.HasIndex(u => u.DriverId)
                .IsUnique()
                .HasDatabaseName("IX_users_DriverId");

            entity.HasOne(u => u.Driver)
                .WithOne()
                .HasForeignKey<ApplicationUser>(u => u.DriverId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
