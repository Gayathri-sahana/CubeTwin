using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CubeTwin.Api.Tests;

public class ControllersUnitTests
{
    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    [Fact]
    public async Task ParcelsController_CreateGetUpdate_UsesMetresInApiAndDatabase()
    {
        await using var db = CreateInMemoryDb();
        var controller = new ParcelsController(db);

        // Create parcel: 0.30 x 0.20 x 0.15 m, 10 kg
        var createResult = await controller.Create(new CreateParcelRequest
        {
            TrackingNumber = "CT-TEST-1",
            Destination = "Pune",
            LengthM = 0.30m,
            WidthM = 0.20m,
            HeightM = 0.15m,
            WeightKg = 10m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Received,
            TruckId = null
        });

        var createdAt = Assert.IsType<CreatedAtActionResult>(createResult.Result);
        var created = Assert.IsType<ParcelResponse>(createdAt.Value);
        Assert.Equal(0.30m, created.LengthM);
        Assert.Equal(0.20m, created.WidthM);
        Assert.Equal(0.15m, created.HeightM);
        Assert.Equal(10m, created.WeightKg);

        // Verify stored DB entity is in metres
        var stored = await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == created.Id);
        Assert.Equal(0.30m, stored.Length);
        Assert.Equal(0.20m, stored.Width);
        Assert.Equal(0.15m, stored.Height);
        Assert.Equal(10m, stored.Weight);

        // GET by id returns metres
        var getResult = await controller.GetById(created.Id);
        var fetched = Assert.IsType<ParcelResponse>(getResult.Value);
        Assert.Equal(0.30m, fetched.LengthM);
        Assert.Equal(0.20m, fetched.WidthM);
        Assert.Equal(0.15m, fetched.HeightM);
        Assert.Equal(10m, fetched.WeightKg);

        // Update parcel: 0.45 x 0.30 x 0.20 m, 12.5 kg (no conversion)
        var updateResult = await controller.Update(created.Id, new UpdateParcelRequest
        {
            TrackingNumber = "CT-TEST-1",
            Destination = "Delhi",
            LengthM = 0.45m,
            WidthM = 0.30m,
            HeightM = 0.20m,
            WeightKg = 12.5m,
            DeliverySequence = 2,
            Fragile = true,
            Status = ParcelStatus.Sorted,
            TruckId = null
        });

        var updated = Assert.IsType<ParcelResponse>(updateResult.Value);
        Assert.Equal(0.45m, updated.LengthM);
        Assert.Equal(0.30m, updated.WidthM);
        Assert.Equal(0.20m, updated.HeightM);
        Assert.Equal(12.5m, updated.WeightKg);

        var storedAfterUpdate = await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == created.Id);
        Assert.Equal(0.45m, storedAfterUpdate.Length);
        Assert.Equal(0.30m, storedAfterUpdate.Width);
        Assert.Equal(0.20m, storedAfterUpdate.Height);
        Assert.Equal(12.5m, storedAfterUpdate.Weight);
    }

    [Fact]
    public async Task TrucksController_CreateGetUpdate_UsesMetresInApiAndDatabase()
    {
        await using var db = CreateInMemoryDb();
        var controller = new TrucksController(db);

        // Create truck: 7.0 x 2.5 x 2.8 m, 100 kg capacity
        var createResult = await controller.Create(new CreateTruckRequest
        {
            TruckCode = "TRK-901",
            RegistrationNumber = "MH-12-XY-0001",
            TruckType = "Box Truck",
            LengthM = 7m,
            WidthM = 2.5m,
            HeightM = 2.8m,
            MaxWeightCapacityKg = 100m,
            Status = TruckStatus.Available
        });

        var createdAt = Assert.IsType<CreatedAtActionResult>(createResult.Result);
        var created = Assert.IsType<TruckResponse>(createdAt.Value);
        Assert.Equal(7m, created.LengthM);
        Assert.Equal(2.5m, created.WidthM);
        Assert.Equal(2.8m, created.HeightM);
        Assert.Equal(100m, created.MaxWeightCapacityKg);

        // Verify stored DB entity is in metres
        var stored = await db.Trucks.AsNoTracking().SingleAsync(t => t.Id == created.Id);
        Assert.Equal(7m, stored.Length);
        Assert.Equal(2.5m, stored.Width);
        Assert.Equal(2.8m, stored.Height);
        Assert.Equal(100m, stored.MaxWeightCapacity);

        // GET all returns metres
        var getAllResult = await controller.GetAll();
        var list = Assert.IsType<List<TruckResponse>>(getAllResult.Value);
        var item = Assert.Single(list);
        Assert.Equal(7m, item.LengthM);
        Assert.Equal(2.5m, item.WidthM);
        Assert.Equal(2.8m, item.HeightM);
        Assert.Equal(100m, item.MaxWeightCapacityKg);

        // Update truck: 8.5 x 2.6 x 3.0 m, 150 kg capacity
        var updateResult = await controller.Update(created.Id, new UpdateTruckRequest
        {
            TruckCode = "TRK-901",
            RegistrationNumber = "MH-12-XY-0001",
            TruckType = "Box Truck",
            LengthM = 8.5m,
            WidthM = 2.6m,
            HeightM = 3.0m,
            MaxWeightCapacityKg = 150m,
            Status = TruckStatus.InUse
        });

        var updated = Assert.IsType<TruckResponse>(updateResult.Value);
        Assert.Equal(8.5m, updated.LengthM);
        Assert.Equal(2.6m, updated.WidthM);
        Assert.Equal(3.0m, updated.HeightM);
        Assert.Equal(150m, updated.MaxWeightCapacityKg);

        var storedAfterUpdate = await db.Trucks.AsNoTracking().SingleAsync(t => t.Id == created.Id);
        Assert.Equal(8.5m, storedAfterUpdate.Length);
        Assert.Equal(2.6m, storedAfterUpdate.Width);
        Assert.Equal(3.0m, storedAfterUpdate.Height);
        Assert.Equal(150m, storedAfterUpdate.MaxWeightCapacity);
    }

    [Fact]
    public async Task ExistingDatabaseRecords_AreReturnedInMetresWithoutModifyingStoredValues()
    {
        await using var db = CreateInMemoryDb();

        // Seed existing DB records directly in metres
        var existingTruck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-EXISTING",
            RegistrationNumber = "KA-01-EX-1111",
            TruckType = "Box Truck",
            Length = 7m,
            Width = 2.5m,
            Height = 2.8m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Available
        };
        var existingParcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-EXISTING",
            Destination = "Bengaluru",
            Length = 0.30m,
            Width = 0.20m,
            Height = 0.15m,
            Weight = 10m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Loaded,
            TruckId = "TRK-EXISTING"
        };

        db.Trucks.Add(existingTruck);
        db.Parcels.Add(existingParcel);
        await db.SaveChangesAsync();

        var trucksController = new TrucksController(db);
        var parcelsController = new ParcelsController(db);

        var truckResp = (await trucksController.GetById(existingTruck.Id)).Value!;
        Assert.Equal(7m, truckResp.LengthM);
        Assert.Equal(2.5m, truckResp.WidthM);
        Assert.Equal(2.8m, truckResp.HeightM);
        Assert.Equal(100m, truckResp.MaxWeightCapacityKg);
        Assert.Equal(1, truckResp.ParcelCount);
        Assert.Equal(10m, truckResp.AssignedWeight);
        Assert.Equal(90m, truckResp.RemainingWeight);

        var parcelResp = (await parcelsController.GetById(existingParcel.Id)).Value!;
        Assert.Equal(0.30m, parcelResp.LengthM);
        Assert.Equal(0.20m, parcelResp.WidthM);
        Assert.Equal(0.15m, parcelResp.HeightM);
        Assert.Equal(10m, parcelResp.WeightKg);
        Assert.Equal("TRK-EXISTING", parcelResp.TruckId);
    }

    [Fact]
    public async Task ParcelsController_ReadsDeliveredParcelStatusWithoutError()
    {
        await using var db = CreateInMemoryDb();
        var deliveredStatus = Enum.Parse<ParcelStatus>("Delivered");

        var deliveredParcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "DLV-1001",
            Destination = "Bengaluru",
            Length = 0.30m,
            Width = 0.20m,
            Height = 0.15m,
            Weight = 5m,
            DeliverySequence = 1,
            Fragile = false,
            Status = deliveredStatus,
            MeasurementStatus = MeasurementStatus.MANUAL,
            TruckId = "TRK-104"
        };

        db.Parcels.Add(deliveredParcel);
        await db.SaveChangesAsync();

        var parcelsController = new ParcelsController(db);
        var all = (await parcelsController.GetAll()).Value!;
        var fetched = Assert.Single(all);
        Assert.Equal(ParcelStatus.Delivered, fetched.Status);
        Assert.Equal("DLV-1001", fetched.TrackingNumber);
    }

    [Fact]
    public async Task ParcelsController_Delete_BlocksLoadingPlanReferencedParcel_WithPlanCode_AndAllowsUnreferenced()
    {
        await using var db = CreateInMemoryDb();

        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-DEL-1",
            RegistrationNumber = "REG-DEL-1",
            TruckType = "Box",
            Length = 5m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 1000m,
            Status = TruckStatus.Available
        };
        var lockedParcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CV-LOCKED-1",
            Destination = "Hub",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.3m,
            Weight = 10m,
            DeliverySequence = 1,
            Status = ParcelStatus.Loading,
            MeasurementStatus = MeasurementStatus.VERIFIED,
            TruckId = truck.TruckCode
        };
        var freeParcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CV-FREE-1",
            Destination = "Hub",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.3m,
            Weight = 5m,
            DeliverySequence = 2,
            Status = ParcelStatus.Received,
            MeasurementStatus = MeasurementStatus.MANUAL
        };
        var plan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-20261205-2276",
            TruckId = truck.Id,
            Status = LoadingPlanStatus.Confirmed,
            TotalWeightKg = 10m,
            MaxWeightCapacityKg = 1000m
        };
        var item = new LoadingPlanItem
        {
            Id = Guid.NewGuid(),
            LoadingPlanId = plan.Id,
            ParcelId = lockedParcel.Id,
            IsPlaced = true
        };

        db.Trucks.Add(truck);
        db.Parcels.AddRange(lockedParcel, freeParcel);
        db.LoadingPlans.Add(plan);
        db.LoadingPlanItems.Add(item);
        await db.SaveChangesAsync();

        var controller = new ParcelsController(db);

        // Locked parcel returns 409 Conflict with actual LoadingPlan code and preserves records
        var blocked = await controller.Delete(lockedParcel.Id);
        var conflict = Assert.IsType<ConflictObjectResult>(blocked);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Contains("LP-20261205-2276", problem.Detail);
        Assert.True(await db.Parcels.AnyAsync(p => p.Id == lockedParcel.Id));
        Assert.True(await db.LoadingPlans.AnyAsync(lp => lp.Id == plan.Id));

        // Unreferenced parcel still deletes cleanly
        var deleted = await controller.Delete(freeParcel.Id);
        Assert.IsType<NoContentResult>(deleted);
        Assert.False(await db.Parcels.AnyAsync(p => p.Id == freeParcel.Id));
    }
}

