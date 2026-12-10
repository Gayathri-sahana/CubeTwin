using System.ComponentModel.DataAnnotations;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace CubeTwin.Api.Tests;

public class TrackingNumberUniquenessTests
{
    private sealed class UniqueCollisionDbContext : CubeTwinDbContext
    {
        private int _remainingCollisions;
        private readonly string _constraintName;
        public int SaveChangesCallCount { get; private set; }

        public UniqueCollisionDbContext(
            DbContextOptions<CubeTwinDbContext> options,
            int collisionsToSimulate,
            string constraintName = "UX_parcels_TrackingNumber_Normalized")
            : base(options)
        {
            _remainingCollisions = collisionsToSimulate;
            _constraintName = constraintName;
        }

        public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCallCount++;
            if (_remainingCollisions > 0)
            {
                _remainingCollisions--;
                var pg = CreatePostgresUniqueViolation(_constraintName);
                throw new DbUpdateException("Simulated concurrent tracking-number collision", pg);
            }

            return base.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class StubImageStorage : IImageStorageService
    {
        public List<string> SavedReferences { get; } = [];
        public List<string> DeletedReferences { get; } = [];

        public Task<string> SaveImageAsync(Stream content, string originalFileName, CancellationToken cancellationToken = default)
        {
            var imageRef = $"uploaded-{Guid.NewGuid():N}.jpg";
            SavedReferences.Add(imageRef);
            return Task.FromResult(imageRef);
        }

        public Task<Stream?> OpenReadAsync(string imageReference, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream?>(null);

        public bool Exists(string imageReference) =>
            SavedReferences.Contains(imageReference) && !DeletedReferences.Contains(imageReference);

        public Task DeleteAsync(string imageReference, CancellationToken cancellationToken = default)
        {
            DeletedReferences.Add(imageReference);
            return Task.CompletedTask;
        }

        public string GetContentType(string imageReference) => "image/jpeg";
    }

    private sealed class StubDetectionService : IParcelDetectionService
    {
        public DetectionResultDto AnalyzeImage(byte[] imageBytes, ProcessParcelImageRequest? request = null)
            => throw new NotImplementedException();
    }

    private sealed class DeterministicParcelRegistrationService : ParcelRegistrationService
    {
        private readonly Queue<string> _generated;
        public int GenerateCallCount { get; private set; }
        public StubImageStorage Storage { get; }

        public DeterministicParcelRegistrationService(
            CubeTwinDbContext db,
            IEnumerable<string> generatedTrackingNumbers,
            StubImageStorage? storage = null)
            : base(db, storage ??= new StubImageStorage(), new ParcelDimensionService(), new StubDetectionService())
        {
            Storage = storage;
            _generated = new Queue<string>(generatedTrackingNumbers);
        }

        protected override Task<string> GenerateTrackingNumberAsync(CancellationToken ct)
        {
            GenerateCallCount++;
            return Task.FromResult(_generated.Dequeue());
        }
    }

    private static PostgresException CreatePostgresUniqueViolation(string constraintName)
    {
        // Construct PostgresException with SqlState 23505 and the target constraint name.
        return new PostgresException(
            messageText: $"duplicate key value violates unique constraint \"{constraintName}\"",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: PostgresErrorCodes.UniqueViolation,
            detail: null,
            hint: null,
            position: 0,
            internalPosition: 0,
            internalQuery: null,
            where: null,
            schemaName: "public",
            tableName: "parcels",
            columnName: null,
            dataTypeName: null,
            constraintName: constraintName,
            file: null,
            line: null,
            routine: null);
    }

    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static CreateParcelRequest BuildCreateRequest(string trackingNumber) => new()
    {
        TrackingNumber = trackingNumber,
        Destination = "Chennai",
        LengthM = 0.4m,
        WidthM = 0.3m,
        HeightM = 0.2m,
        WeightKg = 5m,
        DeliverySequence = 1,
        Fragile = false,
        Status = ParcelStatus.Received
    };

    private static UpdateParcelRequest BuildUpdateRequest(string trackingNumber) => new()
    {
        TrackingNumber = trackingNumber,
        Destination = "Chennai Updated",
        LengthM = 0.4m,
        WidthM = 0.3m,
        HeightM = 0.2m,
        WeightKg = 5m,
        DeliverySequence = 1,
        Fragile = false,
        Status = ParcelStatus.Received
    };

    [Fact]
    public async Task Create_RejectsExactCaseOnlyAndWhitespaceDuplicates_AndPreservesExistingCasing()
    {
        await using var db = CreateInMemoryDb();
        var controller = new ParcelsController(db);

        // Create initial parcel with mixed casing
        var created = await controller.Create(BuildCreateRequest("Ct-Uniq-100"));
        Assert.IsType<CreatedAtActionResult>(created.Result);

        var stored = await db.Parcels.AsNoTracking().SingleAsync();
        Assert.Equal("Ct-Uniq-100", stored.TrackingNumber);

        // 1. Exact duplicate -> 409 Conflict
        var exact = await controller.Create(BuildCreateRequest("Ct-Uniq-100"));
        var exactConflict = Assert.IsType<ConflictObjectResult>(exact.Result);
        Assert.Equal(StatusCodes.Status409Conflict, exactConflict.StatusCode);

        // 2. Case-only difference -> 409 Conflict
        var caseDiff = await controller.Create(BuildCreateRequest("ct-uniq-100"));
        var caseConflict = Assert.IsType<ConflictObjectResult>(caseDiff.Result);
        Assert.Equal(StatusCodes.Status409Conflict, caseConflict.StatusCode);

        // 3. Leading/trailing whitespace + different case -> 409 Conflict
        var padded = await controller.Create(BuildCreateRequest("  CT-UNIQ-100  "));
        var paddedConflict = Assert.IsType<ConflictObjectResult>(padded.Result);
        Assert.Equal(StatusCodes.Status409Conflict, paddedConflict.StatusCode);

        // Original casing remains untouched and only 1 parcel exists
        Assert.Equal(1, await db.Parcels.CountAsync());
        Assert.Equal("Ct-Uniq-100", (await db.Parcels.AsNoTracking().SingleAsync()).TrackingNumber);
    }

    [Fact]
    public async Task Update_AllowsKeepingOwnTrackingNumber_AndRejectsAnotherParcelsTrackingNumber()
    {
        await using var db = CreateInMemoryDb();
        var p1 = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-UPD-001",
            Destination = "Chennai",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 5m,
            DeliverySequence = 1,
            Status = ParcelStatus.Received
        };
        var p2 = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-UPD-002",
            Destination = "Madurai",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 5m,
            DeliverySequence = 2,
            Status = ParcelStatus.Received
        };
        db.Parcels.AddRange(p1, p2);
        await db.SaveChangesAsync();

        var controller = new ParcelsController(db);

        // Updating p1 without changing its own tracking number succeeds
        var keepOwn = await controller.Update(p1.Id, BuildUpdateRequest("CT-UPD-001"));
        Assert.Null(keepOwn.Result);
        Assert.NotNull(keepOwn.Value);
        Assert.Equal("Chennai Updated", keepOwn.Value!.Destination);

        // Updating p1 to p2's tracking number (different case + whitespace) -> 409 Conflict
        var collide = await controller.Update(p1.Id, BuildUpdateRequest("  ct-upd-002  "));
        var conflict = Assert.IsType<ConflictObjectResult>(collide.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
    }

    [Fact]
    public async Task CreateAndUpdate_Return409Conflict_OnConcurrentPostgresUniqueConstraintViolation()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new UniqueCollisionDbContext(options, collisionsToSimulate: 1);
        var controller = new ParcelsController(db);

        var createResult = await controller.Create(BuildCreateRequest("CT-RACE-001"));
        var conflict = Assert.IsType<ConflictObjectResult>(createResult.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Equal("Duplicate tracking number", problem.Title);

        // Now seed a parcel and simulate a concurrent unique violation on Update
        var existing = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "CT-RACE-002",
            Destination = "Chennai",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 5m,
            DeliverySequence = 1,
            Status = ParcelStatus.Received
        };
        db.Parcels.Add(existing);
        await db.SaveChangesAsync();

        await using var updateDb = new UniqueCollisionDbContext(options, collisionsToSimulate: 1);
        var updateController = new ParcelsController(updateDb);
        var updateResult = await updateController.Update(existing.Id, BuildUpdateRequest("CT-RACE-OTHER"));
        var updateConflict = Assert.IsType<ConflictObjectResult>(updateResult.Result);
        Assert.Equal(StatusCodes.Status409Conflict, updateConflict.StatusCode);
    }

    [Fact]
    public async Task CreateImageDraftAsync_RetriesGeneratedTrackingNumberOnCollision_AndSucceeds()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new UniqueCollisionDbContext(options, collisionsToSimulate: 2);
        var service = new DeterministicParcelRegistrationService(
            db,
            ["CV-20261209-1001", "CV-20261209-1002", "CV-20261209-1003"]);

        using var stream = new MemoryStream([1, 2, 3]);
        var created = await service.CreateImageDraftAsync(
            stream, "box.jpg", "Test Box", "Standard", null, 2.5m, false);

        Assert.Equal(3, service.GenerateCallCount);
        Assert.Equal("CV-20261209-1003", created.TrackingNumber);
        Assert.Equal(1, await db.Parcels.CountAsync());
        Assert.Empty(service.Storage.DeletedReferences);
    }

    [Fact]
    public async Task CreateImageDraftAsync_ThrowsConflictException_AndDeletesUploadedImage_WhenAllCollisionRetriesExhausted()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new UniqueCollisionDbContext(options, collisionsToSimulate: 5);
        var service = new DeterministicParcelRegistrationService(
            db,
            ["CV-1", "CV-2", "CV-3", "CV-4", "CV-5"]);

        using var stream = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() =>
            service.CreateImageDraftAsync(stream, "box.jpg", "Test Box", "Standard", null, 2.5m, false));
        Assert.Equal(5, service.GenerateCallCount);
        Assert.Single(service.Storage.SavedReferences);
        Assert.Equal(service.Storage.SavedReferences, service.Storage.DeletedReferences);
    }

    [Fact]
    public async Task ConveyorVisionUploadImage_Returns409Conflict_WhenGeneratedRetriesExhausted()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new UniqueCollisionDbContext(options, collisionsToSimulate: 5);
        var service = new DeterministicParcelRegistrationService(
            db,
            ["CV-U1", "CV-U2", "CV-U3", "CV-U4", "CV-U5"]);
        var controller = new ConveyorVisionController(
            service,
            Options.Create(new ConveyorVisionOptions()));

        var bytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 };
        using var stream = new MemoryStream(bytes);
        IFormFile file = new FormFile(stream, 0, bytes.Length, "file", "box.jpg");

        var result = await controller.UploadImage(file, "Test Box", "Standard", null, 2.5m, false);
        var conflict = Assert.IsType<ConflictObjectResult>(result.Result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Equal("Duplicate tracking number", problem.Title);
        Assert.Equal(service.Storage.SavedReferences, service.Storage.DeletedReferences);
    }

    [Fact]
    public async Task RegisterManualAsync_RetriesGeneratedTrackingNumberOnCollision_AndSucceeds()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new UniqueCollisionDbContext(options, collisionsToSimulate: 2);
        var service = new DeterministicParcelRegistrationService(
            db,
            ["CV-MAN-1", "CV-MAN-2", "CV-MAN-3"]);

        var created = await service.RegisterManualAsync(new ManualParcelRegistrationRequest
        {
            Name = "Manual Box",
            Category = "Standard",
            TrackingNumber = null,
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 3.0m
        });

        Assert.Equal(3, service.GenerateCallCount);
        Assert.Equal(3, db.SaveChangesCallCount);
        Assert.Equal("CV-MAN-3", created.TrackingNumber);
        Assert.Equal(1, await db.Parcels.CountAsync());
    }

    [Fact]
    public async Task RegisterManualAsync_ThrowsConflictException_WhenGeneratedRetriesExhausted()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new UniqueCollisionDbContext(options, collisionsToSimulate: 5);
        var service = new DeterministicParcelRegistrationService(
            db,
            ["CV-M1", "CV-M2", "CV-M3", "CV-M4", "CV-M5"]);

        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() =>
            service.RegisterManualAsync(new ManualParcelRegistrationRequest
            {
                Name = "Manual Box",
                Category = "Standard",
                TrackingNumber = "   ",
                LengthM = 0.4m,
                WidthM = 0.3m,
                HeightM = 0.2m,
                WeightKg = 3.0m
            }));

        Assert.Equal(5, service.GenerateCallCount);
        Assert.Equal(5, db.SaveChangesCallCount);
    }

    [Fact]
    public async Task RegisterManualAsync_DoesNotRetry_WhenUserSuppliedTrackingNumberCollides()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new UniqueCollisionDbContext(options, collisionsToSimulate: 5);
        var service = new DeterministicParcelRegistrationService(db, []);

        await Assert.ThrowsAsync<ParcelRegistrationConflictException>(() =>
            service.RegisterManualAsync(new ManualParcelRegistrationRequest
            {
                Name = "Manual Box",
                Category = "Standard",
                TrackingNumber = "USER-SUPPLIED-001",
                LengthM = 0.4m,
                WidthM = 0.3m,
                HeightM = 0.2m,
                WeightKg = 3.0m
            }));

        Assert.Equal(0, service.GenerateCallCount);
        Assert.Equal(1, db.SaveChangesCallCount);
    }

    [Theory]
    [InlineData("CT\t1001")]
    [InlineData("CT\r1001")]
    [InlineData("CT\n1001")]
    [InlineData("\tCT-1001")]
    [InlineData("CT-1001\r\n")]
    public void TrackingNumberValidation_RejectsControlCharacters_AcrossCreateUpdateAndManualDtos(string badTrackingNumber)
    {
        var createDto = BuildCreateRequest(badTrackingNumber);
        var updateDto = BuildUpdateRequest(badTrackingNumber);
        var manualDto = new ManualParcelRegistrationRequest
        {
            Name = "Box",
            Category = "Standard",
            TrackingNumber = badTrackingNumber,
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 2.0m
        };

        var createErrors = new List<ValidationResult>();
        var updateErrors = new List<ValidationResult>();
        var manualErrors = new List<ValidationResult>();

        Assert.False(Validator.TryValidateObject(createDto, new ValidationContext(createDto), createErrors, validateAllProperties: true));
        Assert.False(Validator.TryValidateObject(updateDto, new ValidationContext(updateDto), updateErrors, validateAllProperties: true));
        Assert.False(Validator.TryValidateObject(manualDto, new ValidationContext(manualDto), manualErrors, validateAllProperties: true));

        Assert.Contains(createErrors, e => e.MemberNames.Contains(nameof(CreateParcelRequest.TrackingNumber)));
        Assert.Contains(updateErrors, e => e.MemberNames.Contains(nameof(UpdateParcelRequest.TrackingNumber)));
        Assert.Contains(manualErrors, e => e.MemberNames.Contains(nameof(ManualParcelRegistrationRequest.TrackingNumber)));
    }

    [Fact]
    public void TrackingNumberValidation_AllowsNormalSpacesToBeTrimmed_AndPreservesCasing()
    {
        var createDto = BuildCreateRequest("  Ct-Valid-100  ");
        var manualDto = new ManualParcelRegistrationRequest
        {
            Name = "Box",
            Category = "Standard",
            TrackingNumber = "  Ct-Valid-100  ",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 2.0m
        };

        Assert.True(Validator.TryValidateObject(createDto, new ValidationContext(createDto), [], validateAllProperties: true));
        Assert.True(Validator.TryValidateObject(manualDto, new ValidationContext(manualDto), [], validateAllProperties: true));
    }
}
