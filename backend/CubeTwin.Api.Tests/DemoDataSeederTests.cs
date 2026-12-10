using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CubeTwin.Api.Tests;

public class DemoDataSeederTests
{
    private sealed class StubImageStorage : IImageStorageService
    {
        public Task<string> SaveImageAsync(Stream content, string originalFileName, CancellationToken cancellationToken = default) => Task.FromResult("stub.jpg");
        public Task<Stream?> OpenReadAsync(string imageReference, CancellationToken cancellationToken = default) => Task.FromResult<Stream?>(null);
        public bool Exists(string imageReference) => false;
        public Task DeleteAsync(string imageReference, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public string GetContentType(string imageReference) => "image/jpeg";
    }

    private sealed class StubDetectionService : IParcelDetectionService
    {
        public DetectionResultDto AnalyzeImage(byte[] imageBytes, ProcessParcelImageRequest? request = null) => throw new NotImplementedException();
    }

    private static DemoDataSeeder BuildSeeder(CubeTwinDbContext db, IAlertService alerts)
    {
        var drivers = new DriverService(db);
        var dimensions = new ParcelDimensionService();
        var registration = new ParcelRegistrationService(db, new StubImageStorage(), dimensions, new StubDetectionService(), alerts: alerts);
        var packing = new ExtremePointPackingService();
        var loadPlans = new LoadPlanService(db, packing, alerts: alerts);
        return new DemoDataSeeder(db, drivers, registration, loadPlans, alerts);
    }

    [Fact]
    public async Task SeedAsync_CreatesConsistentDemoDataset_ReusesLinkedDrivers_AndIsStrictlyIdempotent()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();

        // Seed existing auth accounts & 3 fleet drivers (2 linked to active Driver logins, matching live setup)
        var admin = await Stage2ATestHost.SeedUserAsync(scope, "admin-demo@example.test", AppRole.Administrator);
        var d1 = Stage2ATestHost.SeedDriver(scope, active: true); // unlinked
        var d2 = Stage2ATestHost.SeedDriver(scope, active: true); // linked
        var d3 = Stage2ATestHost.SeedDriver(scope, active: true); // linked
        await Stage2ATestHost.SeedUserAsync(scope, "drv2-demo@example.test", AppRole.Driver, driverId: d2.Id);
        await Stage2ATestHost.SeedUserAsync(scope, "drv3-demo@example.test", AppRole.Driver, driverId: d3.Id);

        var initialUserCount = await db.Users.CountAsync();
        var initialDriverCount = await db.Drivers.CountAsync();

        var seeder = BuildSeeder(db, alerts);

        // First run
        var first = await seeder.SeedAsync();
        Assert.Equal(2, first.TrucksCreated);
        Assert.Equal(2, first.DriversAssigned);
        Assert.Equal(2, first.RoutesCreated);
        Assert.Equal(5, first.StopsCreated);
        Assert.Equal(8, first.ParcelsCreated);
        Assert.Equal(2, first.LoadPlansCreated);
        Assert.Equal(1, first.LoadPlansConfirmed);
        Assert.Equal(1, first.AlertsCreated);

        // Existing users and fleet drivers are untouched (no fake accounts created)
        Assert.Equal(initialUserCount, await db.Users.CountAsync());
        Assert.Equal(initialDriverCount, await db.Drivers.CountAsync());
        Assert.NotNull(await db.Users.FindAsync(admin.Id));

        // Login-linked drivers (d2, d3) were prioritized for the 2 demo trucks
        var activeAssignments = await db.DriverAssignments.AsNoTracking().Where(a => a.IsActive).ToListAsync();
        Assert.Equal(2, activeAssignments.Count);
        Assert.Contains(activeAssignments, a => a.DriverId == d2.Id);
        Assert.Contains(activeAssignments, a => a.DriverId == d3.Id);
        Assert.DoesNotContain(activeAssignments, a => a.DriverId == d1.Id);

        // Verify routes & stops (both Planned, zero invented Delivered events)
        var routes = await db.Routes.AsNoTracking().Include(r => r.Stops).ToListAsync();
        Assert.Equal(2, routes.Count);
        Assert.All(routes, r => Assert.Equal(RouteStatus.Planned, r.Status));
        Assert.Equal(5, routes.Sum(r => r.Stops.Count));
        Assert.All(routes.SelectMany(r => r.Stops), s => Assert.Equal(RouteStopStatus.Pending, s.Status));

        // Verify parcels (4 Loading on confirmed plan, 3 Received on route 2, 1 unassigned Received)
        var parcels = await db.Parcels.AsNoTracking().ToListAsync();
        Assert.Equal(8, parcels.Count);
        Assert.Equal(0, parcels.Count(p => p.Status == ParcelStatus.Delivered));
        Assert.Equal(4, parcels.Count(p => p.Status == ParcelStatus.Loading));
        Assert.Equal(4, parcels.Count(p => p.Status == ParcelStatus.Received));
        Assert.Single(parcels, p => p.TruckId is null && p.TrackingNumber == "DEMO-PKG-008");

        // Verify loading plans (1 Confirmed with 4 placed, 1 Draft with 3 placed)
        var plans = await db.LoadingPlans.AsNoTracking().Include(lp => lp.Items).ToListAsync();
        Assert.Equal(2, plans.Count);
        var confirmedPlan = Assert.Single(plans, lp => lp.Status == LoadingPlanStatus.Confirmed);
        var draftPlan = Assert.Single(plans, lp => lp.Status == LoadingPlanStatus.Draft);
        Assert.Equal(4, confirmedPlan.Items.Count(i => i.IsPlaced));
        Assert.Equal(3, draftPlan.Items.Count(i => i.IsPlaced));

        // Verify operational alerts (auto TruckWeightCapacityNearLimit on DEMO-TRK-02 + demo verification alert on DEMO-PKG-008)
        var allAlerts = await db.Alerts.AsNoTracking().ToListAsync();
        Assert.Contains(allAlerts, a => a.AlertType == AlertType.TruckWeightCapacityNearLimit);
        Assert.Contains(allAlerts, a => a.AlertType == AlertType.ParcelDimensionVerificationRequired);

        var alertCountAfterFirst = allAlerts.Count;
        var notifCountAfterFirst = await db.AlertNotifications.CountAsync();

        // Second run: strictly idempotent — zero duplicates created
        var second = await seeder.SeedAsync();
        Assert.Equal(0, second.TrucksCreated);
        Assert.Equal(0, second.DriversAssigned);
        Assert.Equal(0, second.RoutesCreated);
        Assert.Equal(0, second.StopsCreated);
        Assert.Equal(0, second.ParcelsCreated);
        Assert.Equal(0, second.LoadPlansCreated);
        Assert.Equal(0, second.LoadPlansConfirmed);
        Assert.Equal(0, second.AlertsCreated);

        Assert.Equal(2, await db.Trucks.CountAsync());
        Assert.Equal(2, await db.Routes.CountAsync());
        Assert.Equal(5, await db.RouteStops.CountAsync());
        Assert.Equal(8, await db.Parcels.CountAsync());
        Assert.Equal(2, await db.LoadingPlans.CountAsync());
        Assert.Equal(alertCountAfterFirst, await db.Alerts.CountAsync());
        Assert.Equal(notifCountAfterFirst, await db.AlertNotifications.CountAsync());
    }

    [Fact]
    public async Task SeedAsync_SucceedsSafelyWhenNoFleetDriversExist()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();

        var seeder = BuildSeeder(db, alerts);
        var summary = await seeder.SeedAsync();

        Assert.Equal(2, summary.TrucksCreated);
        Assert.Equal(0, summary.DriversAssigned);
        Assert.Equal(2, summary.RoutesCreated);
        Assert.Equal(5, summary.StopsCreated);
        Assert.Equal(8, summary.ParcelsCreated);
        Assert.Equal(2, summary.LoadPlansCreated);
        Assert.Equal(1, summary.LoadPlansConfirmed);
        Assert.Equal(0, await db.Users.CountAsync());
        Assert.Equal(0, await db.Drivers.CountAsync());
    }
}
