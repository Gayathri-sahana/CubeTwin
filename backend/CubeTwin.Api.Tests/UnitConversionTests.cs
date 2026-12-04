using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Xunit;

namespace CubeTwin.Api.Tests;

public class UnitConversionTests
{
    [Fact]
    public void ParcelConversion_MetresToMmAndBack_IsExact()
    {
        // 0.30 m x 0.20 m x 0.15 m <-> 300 mm x 200 mm x 150 mm
        Assert.Equal(300m, MeasurementUnitConverter.MetresToMm(0.30m));
        Assert.Equal(200m, MeasurementUnitConverter.MetresToMm(0.20m));
        Assert.Equal(150m, MeasurementUnitConverter.MetresToMm(0.15m));

        Assert.Equal(0.30m, MeasurementUnitConverter.MmToMetres(300m));
        Assert.Equal(0.20m, MeasurementUnitConverter.MmToMetres(200m));
        Assert.Equal(0.15m, MeasurementUnitConverter.MmToMetres(150m));
    }

    [Fact]
    public void TruckConversion_MetresToMmAndBack_IsExact()
    {
        // Prompt example: 7 m x 2.5 m x 2.8 m -> 7000 mm x 2500 mm x 2800 mm
        Assert.Equal(7000m, MeasurementUnitConverter.MetresToMm(7m));
        Assert.Equal(2500m, MeasurementUnitConverter.MetresToMm(2.5m));
        Assert.Equal(2800m, MeasurementUnitConverter.MetresToMm(2.8m));

        Assert.Equal(7m, MeasurementUnitConverter.MmToMetres(7000m));
        Assert.Equal(2.5m, MeasurementUnitConverter.MmToMetres(2500m));
        Assert.Equal(2.8m, MeasurementUnitConverter.MmToMetres(2800m));
    }

    [Fact]
    public void LoadingPlanItemPrecision_123_45Mm_ToMetresAndBack_IsLossless()
    {
        // Verifies numeric(12,5) in metres preserves numeric(10,2) mm precision (0.01 mm = 0.00001 m).
        const decimal originalMm = 123.45m;
        var metres = Math.Round(MeasurementUnitConverter.MmToMetres(originalMm), 5, MidpointRounding.AwayFromZero);
        Assert.Equal(0.12345m, metres);

        var restoredMm = Math.Round(MeasurementUnitConverter.MetresToMm(metres), 2, MidpointRounding.AwayFromZero);
        Assert.Equal(123.45m, restoredMm);
    }

    [Fact]
    public void EntityMapper_ParcelRoundTrip_PreservesDbAndApiMetresWithoutConversion()
    {
        var request = new CreateParcelRequest
        {
            TrackingNumber = "CT-9001",
            Destination = "Mumbai",
            LengthM = 0.4401m,
            WidthM = 0.3616m,
            HeightM = 0.4086m,
            WeightKg = 10m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Received,
            TruckId = null
        };

        var entity = new Parcel { Id = Guid.NewGuid() };
        EntityMapper.ApplyToEntity(request, entity);

        // Database entity stores metres and kg; VolumeM3 is canonical, VolumeCm3 is preserved
        Assert.Equal(0.4401m, entity.Length);
        Assert.Equal(0.3616m, entity.Width);
        Assert.Equal(0.4086m, entity.Height);
        Assert.Equal(10m, entity.Weight);
        Assert.Equal(0.065025m, entity.VolumeM3);
        Assert.Equal(65025.00m, entity.VolumeCm3);

        // API response returns metres and kg
        var response = EntityMapper.ToResponse(entity);
        Assert.Equal(0.4401m, response.LengthM);
        Assert.Equal(0.3616m, response.WidthM);
        Assert.Equal(0.4086m, response.HeightM);
        Assert.Equal(10m, response.WeightKg);
    }

    [Fact]
    public void EntityMapper_TruckRoundTrip_PreservesDbAndApiMetresWithoutConversion()
    {
        var request = new CreateTruckRequest
        {
            TruckCode = "trk-200",
            RegistrationNumber = "MH-01-AA-9999",
            TruckType = "Box Truck",
            LengthM = 7m,
            WidthM = 2.5m,
            HeightM = 2.8m,
            MaxWeightCapacityKg = 100m,
            Status = TruckStatus.Available
        };

        var entity = new Truck { Id = Guid.NewGuid() };
        EntityMapper.ApplyToEntity(request, entity);

        // Database entity stores metres and kg
        Assert.Equal(7m, entity.Length);
        Assert.Equal(2.5m, entity.Width);
        Assert.Equal(2.8m, entity.Height);
        Assert.Equal(100m, entity.MaxWeightCapacity);

        // API response returns metres and kg
        var response = EntityMapper.ToResponse(entity, parcelCount: 0, assignedWeight: 0m);
        Assert.Equal(7m, response.LengthM);
        Assert.Equal(2.5m, response.WidthM);
        Assert.Equal(2.8m, response.HeightM);
        Assert.Equal(100m, response.MaxWeightCapacityKg);
    }
}
