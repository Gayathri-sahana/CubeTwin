using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Xunit;
using RouteEntity = CubeTwin.Api.Models.Route;

namespace CubeTwin.Api.Tests;

public class ConveyorVisionRouteIntegrationTests
{
    private sealed class StubImageStorage : IImageStorageService
    {
        public Task<string> SaveImageAsync(Stream stream, string originalFileName, CancellationToken ct = default)
            => Task.FromResult("stub-image.png");

        public Task<Stream?> OpenReadAsync(string imageReference, CancellationToken ct = default)
            => Task.FromResult<Stream?>(null);

        public bool Exists(string imageReference) => false;

        public Task DeleteAsync(string imageReference, CancellationToken ct = default)
            => Task.CompletedTask;

        public string GetContentType(string imageReference) => "image/png";
    }

    private sealed class StubDetectionService : IParcelDetectionService
    {
        public DetectionResultDto AnalyzeImage(byte[] imageBytes, ProcessParcelImageRequest? request = null)
            => new() { ModelAvailable = false };
    }

    private static CubeTwinDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static ParcelRegistrationService CreateService(CubeTwinDbContext db) =>
        new(
            db,
            new StubImageStorage(),
            new ParcelDimensionService(),
            new StubDetectionService());

    private static Truck SeedTruck(CubeTwinDbContext db, string code = "TRK-CV1", decimal maxKg = 500m, TruckStatus status = TruckStatus.Available)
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
            MaxWeightCapacity = maxKg,
            Status = status
        };
        db.Trucks.Add(truck);
        return truck;
    }

    private static (RouteEntity Route, RouteStop Stop1, RouteStop Stop2) SeedRouteWithStops(
        CubeTwinDbContext db,
        Truck truck,
        string routeCode = "RT-CV1",
        RouteStatus routeStatus = RouteStatus.Planned,
        RouteStopStatus stop2Status = RouteStopStatus.Pending)
    {
        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = routeCode,
            RouteName = $"{routeCode} Route",
            TruckId = truck.Id,
            Truck = truck,
            Status = routeStatus,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop1 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            Route = route,
            SequenceNumber = 1,
            StopName = "Alpha Stop",
            Destination = "Alpha City",
            Status = RouteStopStatus.Pending
        };
        var stop2 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            Route = route,
            SequenceNumber = 2,
            StopName = "Beta Stop",
            Destination = "Beta Beach",
            Status = stop2Status
        };
        db.Routes.Add(route);
        db.RouteStops.AddRange(stop1, stop2);
        return (route, stop1, stop2);
    }

    [Fact]
    public async Task RegisterManualAsync_WithTruckRouteStop_PersistsRouteStopAndDerivesDestinationAndSequence()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db);
        var (route, _, stop2) = SeedRouteWithStops(db, truck);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var created = await service.RegisterManualAsync(new ManualParcelRegistrationRequest
        {
            Name = "Medical Kit",
            Category = "Medical Supplies",
            TrackingNumber = "CV-RT-001",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 15m,
            Fragile = true,
            TruckId = truck.Id,
            RouteId = route.Id,
            RouteStopId = stop2.Id
        });

        Assert.Equal(truck.Id, created.TruckId);
        Assert.Equal(route.Id, created.RouteId);
        Assert.Equal(route.RouteCode, created.RouteCode);
        Assert.Equal(stop2.Id, created.RouteStopId);
        Assert.Equal(2, created.RouteStopSequence);
        Assert.Equal(2, created.DeliverySequence);
        Assert.Equal("Beta Beach", created.Destination);

        var parcel = await db.Parcels.AsNoTracking().SingleAsync(p => p.Id == created.Id);
        Assert.Equal(truck.TruckCode, parcel.TruckId);
        Assert.Equal("Beta Beach", parcel.Destination);
        Assert.Equal(2, parcel.DeliverySequence);

        var link = await db.RouteStopParcels.AsNoTracking().SingleAsync(sp => sp.ParcelId == created.Id);
        Assert.Equal(stop2.Id, link.RouteStopId);
    }

    [Fact]
    public async Task RegisterManualAsync_WithoutRoute_SucceedsUnassigned()
    {
        using var db = CreateDb();
        var service = CreateService(db);

        var created = await service.RegisterManualAsync(new ManualParcelRegistrationRequest
        {
            Name = "Loose Box",
            Category = "Standard Box",
            TrackingNumber = "CV-NO-RT-001",
            LengthM = 0.5m,
            WidthM = 0.4m,
            HeightM = 0.3m,
            WeightKg = 10m
        });

        Assert.Null(created.TruckId);
        Assert.Null(created.RouteId);
        Assert.Null(created.RouteStopId);
        Assert.Equal("Hub Intake", created.Destination);
        Assert.Empty(await db.RouteStopParcels.ToListAsync());
    }

    [Fact]
    public async Task RegisterManualAsync_RouteWithoutStop_ThrowsInvalidOperationException()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db);
        var (route, _, _) = SeedRouteWithStops(db, truck);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RegisterManualAsync(new ManualParcelRegistrationRequest
        {
            Name = "Incomplete Route Parcel",
            Category = "Standard Box",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 5m,
            TruckId = truck.Id,
            RouteId = route.Id,
            RouteStopId = null
        }));
    }

    [Fact]
    public async Task RegisterManualAsync_TruckRouteMismatch_ThrowsConflict()
    {
        using var db = CreateDb();
        var truck1 = SeedTruck(db, "TRK-A1");
        var truck2 = SeedTruck(db, "TRK-B2");
        var (route, stop1, _) = SeedRouteWithStops(db, truck1);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() => service.RegisterManualAsync(new ManualParcelRegistrationRequest
        {
            Name = "Mismatch Parcel",
            Category = "Standard Box",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 5m,
            TruckId = truck2.Id,
            RouteId = route.Id,
            RouteStopId = stop1.Id
        }));
    }

    [Fact]
    public async Task RegisterManualAsync_ClosedRouteOrClosedStop_ThrowsConflict()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db);
        var (completedRoute, stopOnCompleted, _) = SeedRouteWithStops(db, truck, "RT-DONE", RouteStatus.Completed);
        var (plannedRoute, _, completedStop) = SeedRouteWithStops(db, truck, "RT-OPEN", RouteStatus.Planned, RouteStopStatus.Completed);
        await db.SaveChangesAsync();

        var service = CreateService(db);

        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() => service.RegisterManualAsync(new ManualParcelRegistrationRequest
        {
            Name = "Closed Route Parcel",
            Category = "Standard Box",
            LengthM = 0.3m,
            WidthM = 0.3m,
            HeightM = 0.3m,
            WeightKg = 5m,
            TruckId = truck.Id,
            RouteId = completedRoute.Id,
            RouteStopId = stopOnCompleted.Id
        }));

        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() => service.RegisterManualAsync(new ManualParcelRegistrationRequest
        {
            Name = "Closed Stop Parcel",
            Category = "Standard Box",
            LengthM = 0.3m,
            WidthM = 0.3m,
            HeightM = 0.3m,
            WeightKg = 5m,
            TruckId = truck.Id,
            RouteId = plannedRoute.Id,
            RouteStopId = completedStop.Id
        }));
    }

    [Fact]
    public async Task RegisterManualAsync_ExceedingTruckWeightCapacity_ThrowsConflictWithoutPersisting()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db, "TRK-LIGHT", maxKg: 20m);
        var (route, stop1, _) = SeedRouteWithStops(db, truck);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() => service.RegisterManualAsync(new ManualParcelRegistrationRequest
        {
            Name = "Heavy Crate",
            Category = "Industrial",
            LengthM = 0.5m,
            WidthM = 0.5m,
            HeightM = 0.5m,
            WeightKg = 25m,
            TruckId = truck.Id,
            RouteId = route.Id,
            RouteStopId = stop1.Id
        }));

        Assert.Empty(await db.Parcels.ToListAsync());
        Assert.Empty(await db.RouteStopParcels.ToListAsync());
    }

    [Fact]
    public async Task UpdateMeasurementsAndVerify_ReassignsRouteStopWithoutDuplicates_AndHydratesRecords()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db);
        var (route, stop1, stop2) = SeedRouteWithStops(db, truck);

        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CV-IMG-101",
            Name = "Draft Parcel",
            Category = "Standard Box",
            Destination = "Hub Intake",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 8m,
            DeliverySequence = 1,
            RegistrationMethod = RegistrationMethod.IMAGE,
            MeasurementStatus = MeasurementStatus.ESTIMATED,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Parcels.Add(parcel);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = parcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        var updated = await service.UpdateMeasurementsAsync(parcel.Id, new UpdateEstimatedDimensionsRequest
        {
            LengthM = 0.45m,
            WidthM = 0.35m,
            HeightM = 0.25m,
            WeightKg = 9m,
            Fragile = false,
            SyncRouteAssignment = true,
            TruckId = truck.Id,
            RouteId = route.Id,
            RouteStopId = stop2.Id
        });

        Assert.NotNull(updated);
        Assert.Equal(stop2.Id, updated!.RouteStopId);
        Assert.Equal("Beta Beach", updated.Destination);
        Assert.Equal(2, updated.RouteStopSequence);
        Assert.Single(await db.RouteStopParcels.Where(sp => sp.ParcelId == parcel.Id).ToListAsync());

        var verified = await service.VerifyMeasurementsAsync(parcel.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.45m,
            WidthM = 0.35m,
            HeightM = 0.25m,
            WeightKg = 9m,
            Fragile = false,
            ConfirmVerification = true,
            SyncRouteAssignment = true,
            TruckId = truck.Id,
            RouteId = route.Id,
            RouteStopId = stop2.Id
        });

        Assert.NotNull(verified);
        Assert.Equal(MeasurementStatus.VERIFIED, verified!.MeasurementStatus);
        Assert.Equal(route.RouteCode, verified.RouteCode);
        Assert.Single(await db.RouteStopParcels.Where(sp => sp.ParcelId == parcel.Id).ToListAsync());

        var all = await service.GetAllAsync(null, null, null);
        Assert.Single(all);
        Assert.Equal(route.RouteCode, all[0].RouteCode);
        Assert.Equal(2, all[0].RouteStopSequence);
    }

    [Fact]
    public async Task VerifyMeasurementsAsync_WithoutSyncFlag_PreservesExistingRouteAssignment()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db);
        var (route, stop1, _) = SeedRouteWithStops(db, truck);

        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CV-IMG-PRESERVE",
            Name = "Image Parcel",
            Category = "Standard Box",
            Destination = stop1.Destination,
            DeliverySequence = stop1.SequenceNumber,
            TruckId = truck.TruckCode,
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 8m,
            RegistrationMethod = RegistrationMethod.IMAGE,
            MeasurementStatus = MeasurementStatus.ESTIMATED,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Parcels.Add(parcel);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = parcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var verified = await service.VerifyMeasurementsAsync(parcel.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.5m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 8m,
            Fragile = false,
            ConfirmVerification = true,
            SyncRouteAssignment = false
        });

        Assert.NotNull(verified);
        Assert.Equal(stop1.Id, verified!.RouteStopId);
        Assert.Equal(route.RouteCode, verified.RouteCode);
    }

    [Fact]
    public async Task VerifyMeasurementsAsync_LockedInConfirmedLoadingPlan_BlocksRouteChange()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db);
        var (route, stop1, stop2) = SeedRouteWithStops(db, truck);

        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CV-LOCKED-01",
            Name = "Locked Parcel",
            Category = "Standard Box",
            Destination = stop1.Destination,
            DeliverySequence = stop1.SequenceNumber,
            TruckId = truck.TruckCode,
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 8m,
            RegistrationMethod = RegistrationMethod.IMAGE,
            MeasurementStatus = MeasurementStatus.ESTIMATED,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Parcels.Add(parcel);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = parcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        var plan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-LOCK-1",
            TruckId = truck.Id,
            Status = LoadingPlanStatus.Confirmed
        };
        db.LoadingPlans.Add(plan);
        db.LoadingPlanItems.Add(new LoadingPlanItem
        {
            Id = Guid.NewGuid(),
            LoadingPlanId = plan.Id,
            ParcelId = parcel.Id,
            IsPlaced = true
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);
        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() => service.VerifyMeasurementsAsync(parcel.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 8m,
            Fragile = false,
            ConfirmVerification = true,
            SyncRouteAssignment = true,
            TruckId = truck.Id,
            RouteId = route.Id,
            RouteStopId = stop2.Id
        }));
    }

    [Fact]
    public async Task UpdateMeasurementsAsync_DeliveredParcelRouteChange_ThrowsConflict()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db);
        var (route, stop1, _) = SeedRouteWithStops(db, truck);
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CV-DELIVERED-01",
            Name = "Delivered Parcel",
            Category = "Standard Box",
            Destination = "Old Dest",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 8m,
            Status = ParcelStatus.Delivered,
            RegistrationMethod = RegistrationMethod.IMAGE,
            MeasurementStatus = MeasurementStatus.VERIFIED,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Parcels.Add(parcel);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() => service.UpdateMeasurementsAsync(parcel.Id, new UpdateEstimatedDimensionsRequest
        {
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 8m,
            Fragile = false,
            SyncRouteAssignment = true,
            TruckId = truck.Id,
            RouteId = route.Id,
            RouteStopId = stop1.Id
        }));
    }

    [Fact]
    public async Task ConveyorVisionController_ReturnsBadRequestForInvalidRouteSelection_AndConflictForMismatch()
    {
        using var db = CreateDb();
        var truck1 = SeedTruck(db, "TRK-CTRL1");
        var truck2 = SeedTruck(db, "TRK-CTRL2");
        var (route, stop1, _) = SeedRouteWithStops(db, truck1);
        await db.SaveChangesAsync();

        var service = CreateService(db);
        var controller = new ConveyorVisionController(service, Options.Create(new ConveyorVisionOptions()));

        var badResult = await controller.RegisterManual(new ManualParcelRegistrationRequest
        {
            Name = "Bad Route Pair",
            Category = "Standard Box",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 5m,
            TruckId = truck1.Id,
            RouteId = route.Id,
            RouteStopId = null
        }, CancellationToken.None);
        Assert.IsType<BadRequestObjectResult>(badResult.Result);

        var conflictResult = await controller.RegisterManual(new ManualParcelRegistrationRequest
        {
            Name = "Truck Mismatch",
            Category = "Standard Box",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 5m,
            TruckId = truck2.Id,
            RouteId = route.Id,
            RouteStopId = stop1.Id
        }, CancellationToken.None);
        Assert.IsType<ConflictObjectResult>(conflictResult.Result);
    }

    [Fact]
    public async Task VerifyMeasurementsAsync_PreservesImageAndRoute_AndFailedVerifyKeepsPending()
    {
        using var db = CreateDb();
        var truck = SeedTruck(db, "TRK-VFY");
        var (route, stop1, _) = SeedRouteWithStops(db, truck);

        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CV-VFY-01",
            Name = "Verify Queue Parcel",
            Category = "Standard Box",
            Destination = stop1.Destination,
            DeliverySequence = stop1.SequenceNumber,
            TruckId = truck.TruckCode,
            ImageReference = "parcel-vfy-01.jpg",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 8m,
            RegistrationMethod = RegistrationMethod.IMAGE,
            MeasurementStatus = MeasurementStatus.ESTIMATED,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Parcels.Add(parcel);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = parcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        // Failed verification keeps parcel in ESTIMATED state for retry
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.VerifyMeasurementsAsync(parcel.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 8m,
            ConfirmVerification = false
        }));
        var afterFailure = await service.GetByIdAsync(parcel.Id);
        Assert.NotNull(afterFailure);
        Assert.Equal(MeasurementStatus.ESTIMATED, afterFailure!.MeasurementStatus);

        // Successful verification sets VERIFIED while preserving image, truck, and route stop
        var verified = await service.VerifyMeasurementsAsync(parcel.Id, new VerifyParcelMeasurementsRequest
        {
            LengthM = 0.42m,
            WidthM = 0.31m,
            HeightM = 0.22m,
            WeightKg = 8.5m,
            ConfirmVerification = true,
            SyncRouteAssignment = false
        });

        Assert.NotNull(verified);
        Assert.Equal(MeasurementStatus.VERIFIED, verified!.MeasurementStatus);
        Assert.Equal("parcel-vfy-01.jpg", verified.ImageReference);
        Assert.Equal(truck.Id, verified.TruckId);
        Assert.Equal(route.Id, verified.RouteId);
        Assert.Equal(stop1.Id, verified.RouteStopId);
    }

    private sealed class StubPythonVisionClient(bool available) : IPythonVisionClient
    {
        public Task<(bool Available, string Message)> CheckHealthAsync(CancellationToken ct = default)
            => Task.FromResult((available, available ? "Online" : "Offline"));

        public Task<DetectionResultDto?> EstimateAsync(
            byte[] imageBytes,
            string fileName,
            ProcessParcelImageRequest? request,
            CancellationToken ct = default)
            => Task.FromResult(available
                ? new DetectionResultDto
                {
                    ModelAvailable = true,
                    ModelUsed = "IDEA-Research/grounding-dino-tiny + depth-anything/Depth-Anything-V2-Metric-Indoor-Small-hf + OpenCV",
                    StatusMessage = "Estimated via Python vision service.",
                    EstimatedLengthM = 0.40m,
                    EstimatedWidthM = 0.30m,
                    EstimatedHeightM = 0.20m,
                    ConfidenceScore = 0.91m
                }
                : null);
    }

    private sealed class StubOnnxDisabled : IOnnxInferenceService
    {
        public bool IsModelAvailable => false;
        public string ModelStatusMessage => "Optional YOLO ONNX fallback model not present.";
        public List<BoundingBoxDto> Detect(PreprocessedImageResult image) => [];
    }

    [Fact]
    public async Task ParcelDetectionService_UsesPythonPipelineWithoutRequiringOnnx_AndReportsAccurateStatus()
    {
        var imageProcessing = new ImageProcessingService();
        var scaleCalibration = new ScaleCalibrationService(Options.Create(new ConveyorVisionOptions()));
        var options = Options.Create(new ConveyorVisionOptions());

        // Create a tiny valid 1x1 PNG in memory
        using var mat = new OpenCvSharp.Mat(10, 10, OpenCvSharp.MatType.CV_8UC3, new OpenCvSharp.Scalar(255, 255, 255));
        var pngBytes = mat.ToBytes(".png");

        var onlineService = new ParcelDetectionService(
            imageProcessing,
            new StubOnnxDisabled(),
            scaleCalibration,
            options,
            new StubPythonVisionClient(available: true));

        var okResult = await onlineService.AnalyzeImageAsync(pngBytes, "test.png");
        Assert.True(okResult.ModelAvailable);
        Assert.Contains("grounding-dino-tiny", okResult.ModelUsed);

        var offlineService = new ParcelDetectionService(
            imageProcessing,
            new StubOnnxDisabled(),
            scaleCalibration,
            options,
            new StubPythonVisionClient(available: false));

        var offlineResult = await offlineService.AnalyzeImageAsync(pngBytes, "test.png");
        Assert.False(offlineResult.ModelAvailable);
        Assert.DoesNotContain("YOLO", offlineResult.StatusMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("uvicorn app:app --host 127.0.0.1 --port 8001", offlineResult.StatusMessage);
    }

    [Fact]
    public async Task ParcelRegistrationService_GetAllAsync_ExcludeVerified_FiltersOutVerifiedParcels()
    {
        using var db = CreateDb();
        var service = CreateService(db);

        db.Parcels.AddRange(
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "CV-PEND-1",
                Destination = "Hub",
                RegistrationMethod = RegistrationMethod.IMAGE,
                MeasurementStatus = MeasurementStatus.PENDING,
                DeliverySequence = 1,
                Status = ParcelStatus.Received
            },
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "CV-EST-1",
                Destination = "Hub",
                Length = 0.4m,
                Width = 0.3m,
                Height = 0.2m,
                Weight = 5m,
                RegistrationMethod = RegistrationMethod.IMAGE,
                MeasurementStatus = MeasurementStatus.ESTIMATED,
                DeliverySequence = 2,
                Status = ParcelStatus.Received
            },
            new Parcel
            {
                Id = Guid.NewGuid(),
                TrackingNumber = "CV-VER-1",
                Destination = "Hub",
                Length = 0.4m,
                Width = 0.3m,
                Height = 0.2m,
                Weight = 5m,
                RegistrationMethod = RegistrationMethod.IMAGE,
                MeasurementStatus = MeasurementStatus.VERIFIED,
                DeliverySequence = 3,
                Status = ParcelStatus.Received
            });
        await db.SaveChangesAsync();

        var allImage = await service.GetAllAsync(null, RegistrationMethod.IMAGE, null, excludeVerified: false);
        Assert.Equal(3, allImage.Count);

        var pendingOnly = await service.GetAllAsync(null, RegistrationMethod.IMAGE, null, excludeVerified: true);
        Assert.Equal(2, pendingOnly.Count);
        Assert.DoesNotContain(pendingOnly, p => p.MeasurementStatus == MeasurementStatus.VERIFIED);
        Assert.Contains(pendingOnly, p => p.TrackingNumber == "CV-PEND-1");
        Assert.Contains(pendingOnly, p => p.TrackingNumber == "CV-EST-1");
    }
}
