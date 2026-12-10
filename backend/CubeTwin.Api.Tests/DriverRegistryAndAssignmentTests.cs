using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace CubeTwin.Api.Tests;

public class DriverRegistryAndAssignmentTests
{
    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static Truck SeedTruck(CubeTwinDbContext db, string code = "TRK-101")
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = code,
            RegistrationNumber = $"REG-{code}",
            TruckType = "Box Truck",
            Length = 5m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 1500m,
            Status = TruckStatus.Available
        };
        db.Trucks.Add(truck);
        db.SaveChanges();
        return truck;
    }

    [Fact]
    public async Task RegisterDriver_AutoGeneratesCode_AndMasksSensitiveLicence()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);

        var first = await service.CreateAsync(new CreateDriverRequest(
            "Aarav Sharma",
            "+91-9800000001",
            "DL1420250012345",
            DateOnly.FromDateTime(DateTime.UtcNow.AddYears(2)),
            true));

        var second = await service.CreateAsync(new CreateDriverRequest(
            "Priya Nair",
            null,
            null,
            null,
            true));

        Assert.True(first.Succeeded);
        Assert.Equal("DRV-0001", first.Value!.DriverCode);
        Assert.True(first.Value.HasDrivingLicence);
        Assert.Equal("***********2345", first.Value.MaskedDrivingLicenceNumber);
        Assert.Equal(DriverLicenceStatus.Valid, first.Value.LicenceStatus);

        Assert.True(second.Succeeded);
        Assert.Equal("DRV-0002", second.Value!.DriverCode);
        Assert.False(second.Value.HasDrivingLicence);
        Assert.Null(second.Value.MaskedDrivingLicenceNumber);
        Assert.Equal(DriverLicenceStatus.NotProvided, second.Value.LicenceStatus);
    }

    [Fact]
    public async Task ListAndFilterDrivers_FiltersByAvailabilityAndSearch()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);
        var truck = SeedTruck(db, "TRK-201");

        var d1 = (await service.CreateAsync(new CreateDriverRequest("Aarav", "9991112222", null, null, true))).Value!;
        var d2 = (await service.CreateAsync(new CreateDriverRequest("Vikram", null, null, null, false))).Value!;
        await service.AssignAsync(d1.Id, truck.Id);

        var assignedOnly = await service.GetAllAsync(availability: DriverAvailabilityStatus.Assigned);
        Assert.Single(assignedOnly);
        Assert.Equal(d1.Id, assignedOnly[0].Id);

        var inactiveOnly = await service.GetAllAsync(availability: DriverAvailabilityStatus.Inactive);
        Assert.Single(inactiveOnly);
        Assert.Equal(d2.Id, inactiveOnly[0].Id);

        var byTruckSearch = await service.GetAllAsync(search: "TRK-201");
        Assert.Single(byTruckSearch);
        Assert.Equal(d1.Id, byTruckSearch[0].Id);
    }

    [Fact]
    public async Task EditDriver_UpdatesProfileAndLicence()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);
        var created = (await service.CreateAsync(new CreateDriverRequest("Old Name", null, "ABC12345", null, true))).Value!;

        var futureDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(15));
        var updated = await service.UpdateAsync(created.Id, new UpdateDriverRequest(
            "New Name",
            "+91-9000011111",
            null,
            futureDate,
            ClearDrivingLicence: true));

        Assert.True(updated.Succeeded);
        Assert.Equal("New Name", updated.Value!.FullName);
        Assert.Equal("+91-9000011111", updated.Value.PhoneNumber);
        Assert.False(updated.Value.HasDrivingLicence);
        Assert.Null(updated.Value.MaskedDrivingLicenceNumber);
        Assert.Equal(DriverLicenceStatus.ExpiringSoon, updated.Value.LicenceStatus);
    }

    [Fact]
    public async Task DeactivateAndActivateDriver_BlocksWhileAssigned_AndSucceedsWhenFree()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);
        var truck = SeedTruck(db, "TRK-301");
        var driver = (await service.CreateAsync(new CreateDriverRequest("Meera", null, null, null, true))).Value!;

        var assign = await service.AssignAsync(driver.Id, truck.Id);
        Assert.True(assign.Succeeded);

        var blocked = await service.DeactivateAsync(driver.Id);
        Assert.False(blocked.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, blocked.Error!.Status);

        var release = await service.ReleaseAssignmentAsync(assign.Value!.Id);
        Assert.True(release.Succeeded);

        var deactivated = await service.DeactivateAsync(driver.Id);
        Assert.True(deactivated.Succeeded);
        Assert.False(deactivated.Value!.IsActive);
        Assert.Equal(DriverAvailabilityStatus.Inactive, deactivated.Value.AvailabilityStatus);

        var activated = await service.ActivateAsync(driver.Id);
        Assert.True(activated.Succeeded);
        Assert.True(activated.Value!.IsActive);
        Assert.Equal(DriverAvailabilityStatus.Available, activated.Value.AvailabilityStatus);
    }

    [Fact]
    public async Task AssignDriver_EnforcesOneToOneRule_OnDriverAndTruck()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);
        var truck1 = SeedTruck(db, "TRK-401");
        var truck2 = SeedTruck(db, "TRK-402");

        var d1 = (await service.CreateAsync(new CreateDriverRequest("Driver One", null, null, null, true))).Value!;
        var d2 = (await service.CreateAsync(new CreateDriverRequest("Driver Two", null, null, null, true))).Value!;

        var firstAssign = await service.AssignAsync(d1.Id, truck1.Id);
        Assert.True(firstAssign.Succeeded);

        // Same driver cannot be assigned to a second truck
        var duplicateDriver = await service.AssignAsync(d1.Id, truck2.Id);
        Assert.False(duplicateDriver.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, duplicateDriver.Error!.Status);

        // Second driver cannot be assigned to already-occupied truck
        var duplicateTruck = await service.AssignAsync(d2.Id, truck1.Id);
        Assert.False(duplicateTruck.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, duplicateTruck.Error!.Status);
    }

    [Fact]
    public async Task SetTruckDriver_ReassignsAndPreservesHistory()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);
        var truck = SeedTruck(db, "TRK-501");

        var d1 = (await service.CreateAsync(new CreateDriverRequest("Driver One", null, null, null, true))).Value!;
        var d2 = (await service.CreateAsync(new CreateDriverRequest("Driver Two", null, null, null, true))).Value!;

        var res1 = await service.SetTruckDriverAsync(truck.Id, d1.Id);
        Assert.True(res1.Succeeded);
        Assert.Equal(d1.Id, res1.Value!.DriverId);

        // Reassign truck to d2
        var res2 = await service.SetTruckDriverAsync(truck.Id, d2.Id);
        Assert.True(res2.Succeeded);
        Assert.Equal(d2.Id, res2.Value!.DriverId);

        var history = await service.GetAssignmentHistoryAsync(truckId: truck.Id);
        Assert.Equal(2, history.Count);
        Assert.Equal(1, history.Count(h => h.IsActive && h.DriverId == d2.Id));
        Assert.Equal(1, history.Count(h => !h.IsActive && h.DriverId == d1.Id && h.ReleasedAtUtc != null));
    }

    [Fact]
    public async Task ReleaseAssignment_TwiceReturnsConflict()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);
        var truck = SeedTruck(db, "TRK-601");
        var driver = (await service.CreateAsync(new CreateDriverRequest("Driver", null, null, null, true))).Value!;

        var assigned = await service.AssignAsync(driver.Id, truck.Id);
        Assert.True(assigned.Succeeded);

        var released = await service.ReleaseAssignmentAsync(assigned.Value!.Id);
        Assert.True(released.Succeeded);
        Assert.False(released.Value!.IsActive);
        Assert.NotNull(released.Value.ReleasedAtUtc);

        var secondRelease = await service.ReleaseAssignmentAsync(assigned.Value.Id);
        Assert.False(secondRelease.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, secondRelease.Error!.Status);
    }

    [Fact]
    public async Task AssignDriver_BlocksInactiveAndExpiredLicenceDrivers()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);
        var truck = SeedTruck(db, "TRK-701");

        var inactive = (await service.CreateAsync(new CreateDriverRequest("Inactive Driver", null, null, null, false))).Value!;
        var expired = (await service.CreateAsync(new CreateDriverRequest(
            "Expired Driver",
            null,
            "DL-EXP-1",
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)),
            true))).Value!;

        var inactiveAssign = await service.AssignAsync(inactive.Id, truck.Id);
        Assert.False(inactiveAssign.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, inactiveAssign.Error!.Status);

        var expiredAssign = await service.AssignAsync(expired.Id, truck.Id);
        Assert.False(expiredAssign.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, expiredAssign.Error!.Status);
    }

    [Fact]
    public async Task TrucksController_IncludesAssignedDriver_AndRoutesRemainUnaffected()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);
        var truck = SeedTruck(db, "TRK-801");

        var route = new Models.Route
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-801",
            RouteName = "North Loop",
            TruckId = truck.Id,
            Status = RouteStatus.Planned,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        db.Routes.Add(route);
        await db.SaveChangesAsync();

        var driver = (await service.CreateAsync(new CreateDriverRequest("Kiran Rao", "+91-9123456789", null, null, true))).Value!;
        await service.AssignAsync(driver.Id, truck.Id);

        var controller = new TrucksController(db, drivers: service);
        var allTrucks = await controller.GetAll();
        var item = Assert.Single(allTrucks.Value!);
        Assert.Equal(driver.Id, item.AssignedDriverId);
        Assert.Equal(driver.DriverCode, item.AssignedDriverCode);
        Assert.Equal("Kiran Rao", item.AssignedDriverName);

        var driverLookup = await controller.GetAssignedDriver(truck.Id);
        var okLookup = Assert.IsType<Microsoft.AspNetCore.Mvc.OkObjectResult>(driverLookup.Result);
        var lookupValue = Assert.IsType<TruckAssignedDriverResponse>(okLookup.Value);
        Assert.True(lookupValue.HasAssignedDriver);
        Assert.Equal("Kiran Rao", lookupValue.FullName);

        // Existing route remains intact
        var persistedRoute = await db.Routes.AsNoTracking().FirstAsync(r => r.Id == route.Id);
        Assert.Equal(truck.Id, persistedRoute.TruckId);
        Assert.Equal(RouteStatus.Planned, persistedRoute.Status);
    }

    [Fact]
    public async Task RegisterDriver_RejectsDuplicateLicenceOrNameAndPhone()
    {
        await using var db = CreateInMemoryDb();
        var service = new DriverService(db);

        var created = await service.CreateAsync(new CreateDriverRequest(
            "Rohan Verma",
            "+91-9888877777",
            "DL-KA-998877",
            null,
            true));
        Assert.True(created.Succeeded);

        var dupLicence = await service.CreateAsync(new CreateDriverRequest(
            "Another Name",
            "+91-9111122222",
            "dl-ka-998877",
            null,
            true));
        Assert.False(dupLicence.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, dupLicence.Error!.Status);

        var dupNamePhone = await service.CreateAsync(new CreateDriverRequest(
            "rohan verma",
            "+91-9888877777",
            null,
            null,
            true));
        Assert.False(dupNamePhone.Succeeded);
        Assert.Equal(StatusCodes.Status409Conflict, dupNamePhone.Error!.Status);
    }
}
