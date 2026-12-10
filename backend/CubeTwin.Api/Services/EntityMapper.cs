using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;

namespace CubeTwin.Api.Services;

/// <summary>
/// Maps between database entities (metres) and canonical API DTOs (metres).
/// </summary>
public static class EntityMapper
{
    public static ParcelResponse ToResponse(Parcel parcel) => new()
    {
        Id = parcel.Id,
        TrackingNumber = parcel.TrackingNumber,
        Destination = parcel.Destination,
        LengthM = parcel.Length,
        WidthM = parcel.Width,
        HeightM = parcel.Height,
        WeightKg = parcel.Weight,
        DeliverySequence = parcel.DeliverySequence,
        Fragile = parcel.Fragile,
        Status = parcel.Status,
        TruckId = parcel.TruckId
    };

    public static void ApplyToEntity(CreateParcelRequest request, Parcel parcel)
    {
        parcel.TrackingNumber = request.TrackingNumber.Trim();
        parcel.Destination = request.Destination.Trim();
        parcel.Length = request.LengthM;
        parcel.Width = request.WidthM;
        parcel.Height = request.HeightM;
        parcel.Weight = request.WeightKg;
        parcel.VolumeM3 = Math.Round(parcel.Length * parcel.Width * parcel.Height, 6, MidpointRounding.AwayFromZero);
        parcel.VolumeCm3 = Math.Round(parcel.VolumeM3 * 1_000_000m, 2, MidpointRounding.AwayFromZero);
        parcel.UpdatedAtUtc = DateTime.UtcNow;
        parcel.DeliverySequence = request.DeliverySequence;
        parcel.Fragile = request.Fragile;
        parcel.Status = request.Status!.Value;
        parcel.TruckId = string.IsNullOrWhiteSpace(request.TruckId) ? null : request.TruckId.Trim();
    }

    public static TruckResponse ToResponse(
        Truck truck,
        int parcelCount,
        decimal assignedWeight,
        DriverAssignment? activeDriverAssignment = null) => new()
    {
        Id = truck.Id,
        TruckCode = truck.TruckCode,
        RegistrationNumber = truck.RegistrationNumber,
        TruckType = truck.TruckType,
        LengthM = truck.Length,
        WidthM = truck.Width,
        HeightM = truck.Height,
        MaxWeightCapacityKg = truck.MaxWeightCapacity,
        Status = truck.Status,
        ParcelCount = parcelCount,
        AssignedWeight = assignedWeight,
        AssignedDriverId = activeDriverAssignment?.DriverId,
        AssignedDriverCode = activeDriverAssignment?.Driver?.DriverCode,
        AssignedDriverName = activeDriverAssignment?.Driver?.FullName,
        AssignedDriverPhoneNumber = activeDriverAssignment?.Driver?.PhoneNumber,
        AssignedDriverLicenceStatus = activeDriverAssignment?.Driver is null
            ? null
            : DriverService.ComputeLicenceStatus(activeDriverAssignment.Driver.LicenceExpiryDate)
    };

    public static void ApplyToEntity(CreateTruckRequest request, Truck truck)
    {
        truck.TruckCode = request.TruckCode.Trim().ToUpperInvariant();
        truck.RegistrationNumber = request.RegistrationNumber.Trim();
        truck.TruckType = request.TruckType.Trim();
        truck.Length = request.LengthM;
        truck.Width = request.WidthM;
        truck.Height = request.HeightM;
        truck.MaxWeightCapacity = request.MaxWeightCapacityKg;
        truck.Status = request.Status!.Value;
    }
}

