using Microsoft.EntityFrameworkCore;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.Data;

public class CubeTwinDbContext : DbContext
{
    public CubeTwinDbContext(DbContextOptions<CubeTwinDbContext> options) : base(options)
    {
    }

    public DbSet<Parcel> Parcels => Set<Parcel>();
    public DbSet<Truck> Trucks => Set<Truck>();
    public DbSet<LoadingPlan> LoadingPlans => Set<LoadingPlan>();
    public DbSet<LoadingPlanItem> LoadingPlanItems => Set<LoadingPlanItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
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

            entity.HasOne(lp => lp.Truck)
                .WithMany()
                .HasForeignKey(lp => lp.TruckId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LoadingPlanItem>(entity =>
        {
            entity.ToTable("loading_plan_items");
            entity.HasKey(i => i.Id);

            entity.HasIndex(i => new { i.LoadingPlanId, i.ParcelId }).IsUnique();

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
    }
}
