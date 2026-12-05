using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

namespace CubeTwin.Api.Tests;

public class AlertIntegrationTriggersTests
{
    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new CubeTwinDbContext(options);
    }

    private sealed class StubImageStorage : IImageStorageService
    {
        public Task<string> SaveImageAsync(Stream imageStream, string originalFileName, CancellationToken ct = default)
            => Task.FromResult("stub-image.png");

        public Task<Stream?> OpenReadAsync(string imageReference, CancellationToken ct = default)
            => Task.FromResult<Stream?>(new MemoryStream([0x89, 0x50, 0x4E, 0x47]));

        public bool Exists(string imageReference) => true;

        public Task DeleteAsync(string imageReference, CancellationToken ct = default) => Task.CompletedTask;

        public string GetContentType(string imageReference) => "image/png";
    }

    private sealed class StubDetectionService(DetectionResultDto result) : IParcelDetectionService
    {
        public DetectionResultDto AnalyzeImage(byte[] imageBytes, ProcessParcelImageRequest? request = null) => result;

        public Task<DetectionResultDto> AnalyzeImageAsync(
            byte[] imageBytes,
            string fileName,
            ProcessParcelImageRequest? request = null,
            CancellationToken ct = default) => Task.FromResult(result);
    }

    private static Truck SeedTruck(CubeTwinDbContext db, string code, decimal capKg = 100m)
    {
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = code,
            RegistrationNumber = $"REG-{code}",
            TruckType = "Box Truck",
            Length = 4m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = capKg,
            Status = TruckStatus.Available
        };
        db.Trucks.Add(truck);
        return truck;
    }

    private static Parcel SeedParcel(
        CubeTwinDbContext db,
        string tracking,
        decimal weightKg,
        ParcelStatus status = ParcelStatus.Received,
        string? truckCode = null,
        MeasurementStatus mStatus = MeasurementStatus.MANUAL,
        string? imageRef = null)
    {
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = tracking,
            Destination = "Mumbai",
            Length = 0.5m,
            Width = 0.4m,
            Height = 0.3m,
            Weight = weightKg,
            DeliverySequence = 1,
            Fragile = false,
            Status = status,
            TruckId = truckCode,
            RegistrationMethod = imageRef is null ? RegistrationMethod.MANUAL : RegistrationMethod.IMAGE,
            MeasurementStatus = mStatus,
            ImageReference = imageRef
        };
        db.Parcels.Add(parcel);
        return parcel;
    }

    [Fact]
    public async Task LoadPlanConfirm_At90And95Percent_TriggersCapacityAlertsAndPreservesTruckStatus()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-CAP-90", capKg: 100m);
        // Historical Delivered parcel must not inflate active utilization
        SeedParcel(db, "P-HIST-50", weightKg: 50m, status: ParcelStatus.Delivered, truckCode: truck.TruckCode);
        var p90 = SeedParcel(db, "P-90", weightKg: 90m);
        var p5 = SeedParcel(db, "P-5", weightKg: 5m);
        await db.SaveChangesAsync();

        var alertService = new AlertService(db);
        var loadPlanService = new LoadPlanService(db, new ExtremePointPackingService(), null, alertService);

        // Confirm 90 kg plan -> Medium alert
        var draft1 = await loadPlanService.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [p90.Id],
            SaveAsDraft = true
        });
        await loadPlanService.ConfirmAsync(draft1.Id!.Value);

        var alertsAfter90 = await db.Alerts.ToListAsync();
        Assert.Single(alertsAfter90);
        Assert.Equal(AlertType.TruckWeightCapacityNearLimit, alertsAfter90[0].AlertType);
        Assert.Equal(AlertSeverity.Medium, alertsAfter90[0].Severity);
        Assert.Equal(AlertStatus.New, alertsAfter90[0].Status);
        Assert.Equal(TruckStatus.Available, (await db.Trucks.SingleAsync(t => t.Id == truck.Id)).Status);

        // Confirm additional 5 kg plan (total 95 kg) -> upgrades existing alert to High without duplicate
        var draft2 = await loadPlanService.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [p5.Id],
            SaveAsDraft = true
        });
        await loadPlanService.ConfirmAsync(draft2.Id!.Value);

        var alertsAfter95 = await db.Alerts.ToListAsync();
        Assert.Single(alertsAfter95);
        Assert.Equal(AlertSeverity.High, alertsAfter95[0].Severity);
        Assert.Equal(TruckStatus.Available, (await db.Trucks.SingleAsync(t => t.Id == truck.Id)).Status);
    }

    [Fact]
    public async Task LoadPlanConfirm_BelowThreshold_DoesNotCreateCapacityAlert()
    {
        await using var db = CreateInMemoryDb();
        var truck = SeedTruck(db, "TRK-CAP-80", capKg: 100m);
        var p80 = SeedParcel(db, "P-80", weightKg: 80m);
        await db.SaveChangesAsync();

        var alertService = new AlertService(db);
        var loadPlanService = new LoadPlanService(db, new ExtremePointPackingService(), null, alertService);

        var draft = await loadPlanService.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [p80.Id],
            SaveAsDraft = true
        });
        await loadPlanService.ConfirmAsync(draft.Id!.Value);

        Assert.Empty(await db.Alerts.ToListAsync());
        Assert.Equal(TruckStatus.Available, (await db.Trucks.SingleAsync(t => t.Id == truck.Id)).Status);
    }

    [Fact]
    public async Task ConveyorVision_DetectionFailure_CreatesAlertAndDeduplicatesRepeatedProcessing()
    {
        await using var db = CreateInMemoryDb();
        var parcel = SeedParcel(db, "CV-FAIL-1", weightKg: 5m, mStatus: MeasurementStatus.PENDING, imageRef: "fail.png");
        await db.SaveChangesAsync();

        var failedDetection = new DetectionResultDto
        {
            ModelAvailable = false,
            StatusMessage = "Vision model could not detect parcel boundaries."
        };
        var alertService = new AlertService(db);
        var registration = new ParcelRegistrationService(
            db,
            new StubImageStorage(),
            new ParcelDimensionService(),
            new StubDetectionService(failedDetection),
            null,
            null,
            alertService);

        await registration.ProcessImageAsync(parcel.Id, null);
        // Repeated processing must not create a duplicate active alert
        await registration.ProcessImageAsync(parcel.Id, null);

        var alerts = await db.Alerts.Include(a => a.RoleRecipients).ToListAsync();
        Assert.Single(alerts);
        Assert.Equal(AlertType.ParcelDimensionDetectionFailed, alerts[0].AlertType);
        Assert.Equal(AlertSeverity.High, alerts[0].Severity);
        Assert.Equal(AlertStatus.New, alerts[0].Status);
        Assert.Contains(alerts[0].RoleRecipients, r => r.Role == UserRole.WarehouseOperator);
    }

    [Fact]
    public async Task ConveyorVision_EstimatedDimensions_RaisesVerificationAlert_AndVerifyResolvesIt()
    {
        await using var db = CreateInMemoryDb();
        var parcel = SeedParcel(db, "CV-EST-1", weightKg: 8m, mStatus: MeasurementStatus.PENDING, imageRef: "est.png");
        await db.SaveChangesAsync();

        var estimatedDetection = new DetectionResultDto
        {
            ModelAvailable = true,
            EstimatedLengthM = 0.45m,
            EstimatedWidthM = 0.35m,
            EstimatedHeightM = null,
            RequiresManualHeight = true,
            ConfidenceScore = 0.88m,
            StatusMessage = "Length and width estimated; manual height verification required."
        };
        var alertService = new AlertService(db);
        var registration = new ParcelRegistrationService(
            db,
            new StubImageStorage(),
            new ParcelDimensionService(),
            new StubDetectionService(estimatedDetection),
            null,
            null,
            alertService);

        await registration.ProcessImageAsync(parcel.Id, null);
        // Repeated processing must not create a duplicate active alert
        await registration.ProcessImageAsync(parcel.Id, null);

        var activeAlerts = await db.Alerts.ToListAsync();
        Assert.Single(activeAlerts);
        Assert.Equal(AlertType.ParcelDimensionVerificationRequired, activeAlerts[0].AlertType);
        Assert.Equal(AlertSeverity.Medium, activeAlerts[0].Severity);
        Assert.Equal(AlertStatus.New, activeAlerts[0].Status);

        // Verify measurements -> resolves alert and writes Resolved history
        await registration.VerifyMeasurementsAsync(parcel.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.45m,
            WidthM = 0.35m,
            HeightM = 0.25m,
            WeightKg = 8m,
            ConfirmVerification = true
        });

        var resolvedAlert = await db.Alerts.Include(a => a.ActivityHistory).SingleAsync();
        Assert.Equal(AlertStatus.Resolved, resolvedAlert.Status);
        Assert.Contains(resolvedAlert.ActivityHistory, h => h.Action == AlertAction.Resolved);

        // Re-processing an already-verified parcel must not raise a new alert
        await registration.ProcessImageAsync(parcel.Id, null);
        Assert.Single(await db.Alerts.ToListAsync());
        Assert.Equal(AlertStatus.Resolved, (await db.Alerts.SingleAsync()).Status);
    }
}
