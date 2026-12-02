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

            entity.Property(p => p.Length).HasPrecision(8, 2);
            entity.Property(p => p.Width).HasPrecision(8, 2);
            entity.Property(p => p.Height).HasPrecision(8, 2);
            entity.Property(p => p.Weight).HasPrecision(10, 2);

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
    }
}
