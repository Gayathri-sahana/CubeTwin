using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace CubeTwin.Api.Services;

public sealed record DemoSeedSummary(
    int TrucksCreated,
    int DriversAssigned,
    int RoutesCreated,
    int StopsCreated,
    int ParcelsCreated,
    int LoadPlansCreated,
    int LoadPlansConfirmed,
    int AlertsCreated);

/// <summary>
/// Safe, idempotent demonstration dataset seeder invoked explicitly via <c>--seed-demo</c>.
/// Never runs on normal application startup, never modifies authentication accounts or registered
/// fleet Driver records, and never deletes existing operational records.
/// </summary>
public sealed class DemoDataSeeder
{
    public const string CommandLineFlag = "--seed-demo";

    private readonly CubeTwinDbContext _db;
    private readonly IDriverService _drivers;
    private readonly IParcelRegistrationService _parcelRegistration;
    private readonly ILoadPlanService _loadPlans;
    private readonly IAlertService _alerts;

    public DemoDataSeeder(
        CubeTwinDbContext db,
        IDriverService drivers,
        IParcelRegistrationService parcelRegistration,
        ILoadPlanService loadPlans,
        IAlertService alerts)
    {
        _db = db;
        _drivers = drivers;
        _parcelRegistration = parcelRegistration;
        _loadPlans = loadPlans;
        _alerts = alerts;
    }

    public static async Task<int> RunFromCommandLineAsync(IServiceProvider services, CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var seeder = scope.ServiceProvider.GetRequiredService<DemoDataSeeder>();
        var summary = await seeder.SeedAsync(ct);

        Console.WriteLine("CubeTwin Demo Data Seeder completed safely:");
        Console.WriteLine($"  Trucks created:        {summary.TrucksCreated}");
        Console.WriteLine($"  Drivers assigned:      {summary.DriversAssigned}");
        Console.WriteLine($"  Routes created:        {summary.RoutesCreated}");
        Console.WriteLine($"  Stops created:         {summary.StopsCreated}");
        Console.WriteLine($"  Parcels created:       {summary.ParcelsCreated}");
        Console.WriteLine($"  Load plans created:    {summary.LoadPlansCreated}");
        Console.WriteLine($"  Load plans confirmed:  {summary.LoadPlansConfirmed}");
        Console.WriteLine($"  Alerts created:        {summary.AlertsCreated}");
        return 0;
    }

    public async Task<DemoSeedSummary> SeedAsync(CancellationToken ct = default)
    {
        var trucksCreated = 0;
        var driversAssigned = 0;
        var routesCreated = 0;
        var stopsCreated = 0;
        var parcelsCreated = 0;
        var loadPlansCreated = 0;
        var loadPlansConfirmed = 0;
        var alertsCreated = 0;

        // 1. Seed 2 clearly labeled demonstration trucks (idempotent by TruckCode).
        var (truck1, truck1Created) = await EnsureTruckAsync(
            truckCode: "DEMO-TRK-01",
            registrationNumber: "TN-01-DM-1001",
            truckType: "Box Truck (Demo)",
            lengthM: 4.20m,
            widthM: 2.10m,
            heightM: 2.00m,
            maxWeightKg: 1500m,
            ct);
        if (truck1Created) trucksCreated++;

        var (truck2, truck2Created) = await EnsureTruckAsync(
            truckCode: "DEMO-TRK-02",
            registrationNumber: "TN-01-DM-2002",
            truckType: "Delivery Van (Demo)",
            lengthM: 3.20m,
            widthM: 1.80m,
            heightM: 1.80m,
            maxWeightKg: 800m,
            ct);
        if (truck2Created) trucksCreated++;

        // 2. Reuse existing active fleet Driver records (prioritizing drivers linked to active login accounts).
        if (await EnsureDriverAssignedToTruckAsync(truck1.Id, ct)) driversAssigned++;
        if (await EnsureDriverAssignedToTruckAsync(truck2.Id, ct)) driversAssigned++;

        // 3. Seed 2 Planned delivery routes with ordered stops (idempotent by RouteCode + SequenceNumber).
        var now = DateTimeOffset.UtcNow;
        var (route1, r1Created, r1StopsCreated, r1Stops) = await EnsureRouteWithStopsAsync(
            routeCode: "DEMO-RT-01",
            routeName: "Chennai North Express (Demo)",
            truckId: truck1.Id,
            stopSpecs:
            [
                (1, "Ambattur Industrial Hub", "Ambattur, Chennai", "Plot 14, Industrial Estate, Ambattur", now.AddHours(2)),
                (2, "Anna Nagar Depot", "Anna Nagar, Chennai", "2nd Avenue Commercial Block, Anna Nagar", now.AddHours(4)),
                (3, "Guindy Logistics Park", "Guindy, Chennai", "SIDCO Industrial Estate, Guindy", now.AddHours(6))
            ],
            ct);
        if (r1Created) routesCreated++;
        stopsCreated += r1StopsCreated;

        var (route2, r2Created, r2StopsCreated, r2Stops) = await EnsureRouteWithStopsAsync(
            routeCode: "DEMO-RT-02",
            routeName: "OMR Tech Corridor (Demo)",
            truckId: truck2.Id,
            stopSpecs:
            [
                (1, "Tidel Park Gate 2", "Taramani, Chennai", "Rajiv Gandhi Salai, Taramani", now.AddHours(1.5)),
                (2, "Sholinganallur Hub", "Sholinganallur, Chennai", "ELCOT SEZ, Sholinganallur", now.AddHours(3.5))
            ],
            ct);
        if (r2Created) routesCreated++;
        stopsCreated += r2StopsCreated;

        // 4. Register 8 realistic demo parcels via IParcelRegistrationService.RegisterManualAsync
        // (respects tracking-number uniqueness, volume calculation, route-stop assignment, and weight capacity sync).
        var parcelSpecs = new (
            string TrackingNumber,
            string Name,
            string Category,
            string Description,
            string Destination,
            decimal LengthM,
            decimal WidthM,
            decimal HeightM,
            decimal WeightKg,
            bool Fragile,
            Guid? TruckId,
            Guid? RouteId,
            Guid? RouteStopId)[]
        {
            // Route 1 (DEMO-TRK-01: 320 kg / 1500 kg -> healthy load for Confirmed 3D Load Plan)
            ("DEMO-PKG-001", "Server Rack Unit (Demo)", "Electronics", "Demo rack-mount server shipment.", "Ambattur, Chennai", 0.90m, 0.60m, 0.50m, 95m, true, truck1.Id, route1.Id, r1Stops[1].Id),
            ("DEMO-PKG-002", "Hydraulic Valve Kit (Demo)", "Industrial", "Demo industrial valve assembly.", "Ambattur, Chennai", 0.70m, 0.50m, 0.45m, 80m, false, truck1.Id, route1.Id, r1Stops[1].Id),
            ("DEMO-PKG-003", "Medical Diagnostic Crate (Demo)", "Healthcare", "Demo temperature-safe diagnostic kit.", "Anna Nagar, Chennai", 0.65m, 0.55m, 0.45m, 65m, true, truck1.Id, route1.Id, r1Stops[2].Id),
            ("DEMO-PKG-004", "Retail Apparel Carton (Demo)", "Retail", "Demo boxed apparel shipment.", "Guindy, Chennai", 0.80m, 0.60m, 0.50m, 80m, false, truck1.Id, route1.Id, r1Stops[3].Id),

            // Route 2 (DEMO-TRK-02: 730 kg / 800 kg = 91.25% -> naturally triggers TruckWeightCapacityNearLimit alert)
            ("DEMO-PKG-005", "UPS Battery Bank (Demo)", "Power Systems", "Demo heavy backup battery unit.", "Taramani, Chennai", 0.75m, 0.55m, 0.45m, 260m, false, truck2.Id, route2.Id, r2Stops[1].Id),
            ("DEMO-PKG-006", "Workstation Pallet (Demo)", "Electronics", "Demo developer workstation bundle.", "Taramani, Chennai", 0.85m, 0.60m, 0.50m, 240m, true, truck2.Id, route2.Id, r2Stops[1].Id),
            ("DEMO-PKG-007", "Network Switch Case (Demo)", "Telecom", "Demo core switch shipment.", "Sholinganallur, Chennai", 0.70m, 0.50m, 0.45m, 230m, true, truck2.Id, route2.Id, r2Stops[2].Id),

            // Unassigned hub-intake parcel (ready for live assignment or deletion demo)
            ("DEMO-PKG-008", "Spare Sensor Box (Demo)", "Warehouse Intake", "Demo unassigned parcel awaiting route assignment.", "Porur, Chennai", 0.45m, 0.35m, 0.30m, 18m, false, null, null, null)
        };

        Guid? intakeParcelId = null;
        foreach (var spec in parcelSpecs)
        {
            var normalized = spec.TrackingNumber.Trim().ToLowerInvariant();
            var existingId = await _db.Parcels
                .AsNoTracking()
                .Where(p => p.TrackingNumber.Trim().ToLower() == normalized)
                .Select(p => (Guid?)p.Id)
                .FirstOrDefaultAsync(ct);

            if (existingId.HasValue)
            {
                if (spec.TrackingNumber == "DEMO-PKG-008")
                    intakeParcelId = existingId.Value;
                continue;
            }

            var created = await _parcelRegistration.RegisterManualAsync(new ManualParcelRegistrationRequest
            {
                TrackingNumber = spec.TrackingNumber,
                Name = spec.Name,
                Category = spec.Category,
                Description = spec.Description,
                Destination = spec.Destination,
                LengthM = spec.LengthM,
                WidthM = spec.WidthM,
                HeightM = spec.HeightM,
                WeightKg = spec.WeightKg,
                Fragile = spec.Fragile,
                TruckId = spec.TruckId,
                RouteId = spec.RouteId,
                RouteStopId = spec.RouteStopId
            }, ct);
            parcelsCreated++;

            if (spec.TrackingNumber == "DEMO-PKG-008")
                intakeParcelId = created.Id;
        }

        // 5. Generate 3D Loading Plans via ILoadPlanService:
        //    - Route 1: Generate + Confirm (demonstrates confirmed 3D load plan & parcel lock)
        //    - Route 2: Generate Draft (ready for live Supervisor confirmation during demo)
        var hasRoute1Plan = await _db.LoadingPlans
            .AsNoTracking()
            .AnyAsync(lp => lp.RouteId == route1.Id, ct);
        if (!hasRoute1Plan)
        {
            var plan1 = await _loadPlans.GenerateAsync(new GenerateLoadPlanRequest
            {
                TruckId = truck1.Id,
                RouteId = route1.Id,
                IncludeAllEligible = true
            }, ct);
            loadPlansCreated++;

            if (plan1.Id.HasValue && plan1.PlacedParcels.Count > 0)
            {
                await _loadPlans.ConfirmAsync(plan1.Id.Value, ct);
                loadPlansConfirmed++;
            }
        }

        var hasRoute2Plan = await _db.LoadingPlans
            .AsNoTracking()
            .AnyAsync(lp => lp.RouteId == route2.Id, ct);
        if (!hasRoute2Plan)
        {
            await _loadPlans.GenerateAsync(new GenerateLoadPlanRequest
            {
                TruckId = truck2.Id,
                RouteId = route2.Id,
                IncludeAllEligible = true
            }, ct);
            loadPlansCreated++;
        }

        // 6. Seed an actionable demo alert for WarehouseOperator via IAlertService (deduplicated).
        //    (TruckWeightCapacityNearLimit on DEMO-TRK-02 is already raised automatically by parcel registration.)
        if (intakeParcelId.HasValue)
        {
            var demoAlertResult = await _alerts.CreateAlertAsync(new CreateAlertRequest
            {
                Category = AlertCategory.Parcel,
                AlertType = AlertType.ParcelDimensionVerificationRequired,
                Severity = AlertSeverity.Medium,
                Title = "Demo: Verify intake parcel DEMO-PKG-008 before dispatch",
                Message = "Demonstration alert: confirm dimensions and assign DEMO-PKG-008 to an outgoing route.",
                DedupeKey = $"DemoSeed:Verification:{intakeParcelId.Value:D}",
                ParcelId = intakeParcelId.Value,
                RecipientRoles = [UserRole.WarehouseOperator]
            }, ct);

            if (demoAlertResult.Succeeded && !demoAlertResult.Deduplicated)
                alertsCreated++;
        }

        return new DemoSeedSummary(
            TrucksCreated: trucksCreated,
            DriversAssigned: driversAssigned,
            RoutesCreated: routesCreated,
            StopsCreated: stopsCreated,
            ParcelsCreated: parcelsCreated,
            LoadPlansCreated: loadPlansCreated,
            LoadPlansConfirmed: loadPlansConfirmed,
            AlertsCreated: alertsCreated);
    }

    private async Task<(Truck Truck, bool Created)> EnsureTruckAsync(
        string truckCode,
        string registrationNumber,
        string truckType,
        decimal lengthM,
        decimal widthM,
        decimal heightM,
        decimal maxWeightKg,
        CancellationToken ct)
    {
        var existing = await _db.Trucks
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TruckCode == truckCode, ct);
        if (existing is not null)
            return (existing, false);

        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = truckCode,
            RegistrationNumber = registrationNumber,
            TruckType = truckType,
            Length = lengthM,
            Width = widthM,
            Height = heightM,
            MaxWeightCapacity = maxWeightKg,
            Status = TruckStatus.Available
        };

        _db.Trucks.Add(truck);
        await _db.SaveChangesAsync(ct);
        return (truck, true);
    }

    private async Task<bool> EnsureDriverAssignedToTruckAsync(Guid truckId, CancellationToken ct)
    {
        var alreadyAssigned = await _db.DriverAssignments
            .AsNoTracking()
            .AnyAsync(a => a.TruckId == truckId && a.IsActive, ct);
        if (alreadyAssigned)
            return false;

        var busyDriverIds = await _db.DriverAssignments
            .AsNoTracking()
            .Where(a => a.IsActive)
            .Select(a => a.DriverId)
            .ToListAsync(ct);

        var linkedDriverIds = await _db.Users
            .AsNoTracking()
            .Where(u => u.DriverId != null && u.IsActive)
            .Select(u => u.DriverId!.Value)
            .ToListAsync(ct);

        var availableDrivers = await _db.Drivers
            .AsNoTracking()
            .Where(d => d.IsActive && !busyDriverIds.Contains(d.Id))
            .OrderBy(d => d.DriverCode)
            .ToListAsync(ct);

        // Prefer active fleet drivers linked to an active Driver login account so Driver Dashboard demos work immediately.
        var candidate = availableDrivers.FirstOrDefault(d => linkedDriverIds.Contains(d.Id))
            ?? availableDrivers.FirstOrDefault();

        if (candidate is null)
            return false;

        var assignResult = await _drivers.AssignAsync(candidate.Id, truckId, ct);
        return assignResult.Succeeded;
    }

    private async Task<(Models.Route Route, bool RouteCreated, int StopsCreated, Dictionary<int, RouteStop> StopsBySeq)>
        EnsureRouteWithStopsAsync(
            string routeCode,
            string routeName,
            Guid truckId,
            IReadOnlyList<(int Seq, string StopName, string Destination, string Address, DateTimeOffset Eta)> stopSpecs,
            CancellationToken ct)
    {
        var route = await _db.Routes
            .Include(r => r.Stops)
            .FirstOrDefaultAsync(r => r.RouteCode == routeCode, ct);

        var routeCreated = false;
        var stopsCreated = 0;

        if (route is null)
        {
            var now = DateTimeOffset.UtcNow;
            route = new Models.Route
            {
                Id = Guid.NewGuid(),
                RouteCode = routeCode,
                RouteName = routeName,
                TruckId = truckId,
                Status = RouteStatus.Planned,
                CreatedAt = now,
                UpdatedAt = now
            };
            _db.Routes.Add(route);
            routeCreated = true;
        }

        foreach (var spec in stopSpecs)
        {
            if (route.Stops.Any(s => s.SequenceNumber == spec.Seq))
                continue;

            var stop = new RouteStop
            {
                Id = Guid.NewGuid(),
                RouteId = route.Id,
                SequenceNumber = spec.Seq,
                StopName = spec.StopName,
                Destination = spec.Destination,
                Address = spec.Address,
                Status = RouteStopStatus.Pending,
                EstimatedArrival = spec.Eta
            };
            route.Stops.Add(stop);
            _db.RouteStops.Add(stop);
            stopsCreated++;
        }

        if (routeCreated || stopsCreated > 0)
            await _db.SaveChangesAsync(ct);

        var stopsBySeq = route.Stops.ToDictionary(s => s.SequenceNumber);
        return (route, routeCreated, stopsCreated, stopsBySeq);
    }
}
