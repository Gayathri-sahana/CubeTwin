using Microsoft.AspNetCore.Http;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace CubeTwin.Api.Tests;

public class AlertServiceTransactionTests
{
    private static DbContextOptions<CubeTwinDbContext> CreateStrictInMemoryOptions(string dbName) =>
        new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(dbName)
            // Intentionally NOT ignoring InMemoryEventId.TransactionIgnoredWarning:
            // AlertService must guard relational transactions with IsRelational().
            .Options;

    private static CreateAlertRequest BuildRequest(string dedupeKey, string title = "Capacity near limit") =>
        new()
        {
            Category = AlertCategory.Truck,
            AlertType = AlertType.TruckWeightCapacityNearLimit,
            Severity = AlertSeverity.Medium,
            Title = title,
            Message = "Truck utilization reached threshold.",
            DedupeKey = dedupeKey,
            ActorRole = UserRole.SystemAdministrator,
            ActorDisplayName = "Test Runner"
        };

    private sealed class RaceSimulatingDbContext : CubeTwinDbContext
    {
        private readonly Func<int, Task>? _onBeforeSave;

        public RaceSimulatingDbContext(
            DbContextOptions<CubeTwinDbContext> options,
            Func<int, Task>? onBeforeSave = null)
            : base(options)
        {
            _onBeforeSave = onBeforeSave;
        }

        public int SaveAttemptCount { get; private set; }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveAttemptCount++;
            if (_onBeforeSave is not null)
                await _onBeforeSave(SaveAttemptCount);

            return await base.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class FakeSavepointTransaction : IDbContextTransaction
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public bool SupportsSavepoints => true;
        public List<string> CreatedSavepoints { get; } = [];
        public List<string> RolledBackSavepoints { get; } = [];
        public List<string> ReleasedSavepoints { get; } = [];
        public bool Committed { get; private set; }
        public bool RolledBack { get; private set; }

        public void Commit() => Committed = true;
        public Task CommitAsync(CancellationToken cancellationToken = default)
        {
            Committed = true;
            return Task.CompletedTask;
        }

        public void Rollback() => RolledBack = true;
        public Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            RolledBack = true;
            return Task.CompletedTask;
        }

        public void CreateSavepoint(string name) => CreatedSavepoints.Add(name);
        public Task CreateSavepointAsync(string name, CancellationToken cancellationToken = default)
        {
            CreatedSavepoints.Add(name);
            return Task.CompletedTask;
        }

        public void RollbackToSavepoint(string name) => RolledBackSavepoints.Add(name);
        public Task RollbackToSavepointAsync(string name, CancellationToken cancellationToken = default)
        {
            RolledBackSavepoints.Add(name);
            return Task.CompletedTask;
        }

        public void ReleaseSavepoint(string name) => ReleasedSavepoints.Add(name);
        public Task ReleaseSavepointAsync(string name, CancellationToken cancellationToken = default)
        {
            ReleasedSavepoints.Add(name);
            return Task.CompletedTask;
        }

        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeTransactionManager : IDbContextTransactionManager
    {
        public FakeSavepointTransaction? ActiveTransaction { get; private set; }
        public IDbContextTransaction? CurrentTransaction => ActiveTransaction;

        public IDbContextTransaction BeginTransaction()
        {
            ActiveTransaction = new FakeSavepointTransaction();
            return ActiveTransaction;
        }

        public Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            ActiveTransaction = new FakeSavepointTransaction();
            return Task.FromResult<IDbContextTransaction>(ActiveTransaction);
        }

        public void CommitTransaction() => ActiveTransaction?.Commit();
        public Task CommitTransactionAsync(CancellationToken cancellationToken = default) =>
            ActiveTransaction?.CommitAsync(cancellationToken) ?? Task.CompletedTask;

        public void RollbackTransaction() => ActiveTransaction?.Rollback();
        public Task RollbackTransactionAsync(CancellationToken cancellationToken = default) =>
            ActiveTransaction?.RollbackAsync(cancellationToken) ?? Task.CompletedTask;

        public void ResetState() => ActiveTransaction = null;
        public Task ResetStateAsync(CancellationToken cancellationToken = default)
        {
            ActiveTransaction = null;
            return Task.CompletedTask;
        }
    }

    private static PostgresException CreatePostgresException(string sqlState, string? constraintName = null) =>
        new("Simulated Postgres error", "ERROR", "ERROR", sqlState, constraintName: constraintName);

    [Fact]
    public async Task CreateAlertAsync_CreatesNewAlert_AndLifecycleWorksWithoutInMemoryTransactionWarning()
    {
        var dbName = Guid.NewGuid().ToString();
        await using var db = new CubeTwinDbContext(CreateStrictInMemoryOptions(dbName));
        var service = new AlertService(db);

        var created = await service.CreateAlertAsync(BuildRequest("TruckCapacity:TRK-1"));

        Assert.True(created.Succeeded);
        Assert.Equal(StatusCodes.Status201Created, created.StatusCode);
        Assert.False(created.Deduplicated);
        Assert.NotNull(created.Data);
        Assert.Equal(AlertStatus.New, created.Data!.Status);
        Assert.NotEmpty(created.Data.RecipientRoles);
        Assert.Single(created.Data.ActivityHistory);

        var alertId = created.Data.Id;
        var ack = await service.AcknowledgeAsync(alertId, new AlertActionRequest { ActorRole = UserRole.OperationsSupervisor });
        Assert.True(ack.Succeeded);
        Assert.Equal(AlertStatus.Acknowledged, ack.Data!.Status);

        var assigned = await service.AssignAsync(alertId, new AssignAlertRequest
        {
            AssignedToRole = UserRole.WarehouseOperator,
            ActorRole = UserRole.OperationsSupervisor
        });
        Assert.True(assigned.Succeeded);
        Assert.Equal(AlertStatus.Assigned, assigned.Data!.Status);

        var started = await service.StartAsync(alertId, new AlertActionRequest { ActorRole = UserRole.WarehouseOperator });
        Assert.True(started.Succeeded);
        Assert.Equal(AlertStatus.InProgress, started.Data!.Status);

        var escalated = await service.EscalateAsync(alertId, new EscalateAlertRequest { ActorRole = UserRole.WarehouseOperator });
        Assert.True(escalated.Succeeded);
        Assert.Equal(1, escalated.Data!.EscalationLevel);

        var resolved = await service.ResolveAsync(alertId, new ResolveAlertRequest
        {
            ResolutionNotes = "Load balanced.",
            ActorRole = UserRole.WarehouseOperator
        });
        Assert.True(resolved.Succeeded);
        Assert.Equal(AlertStatus.Resolved, resolved.Data!.Status);
    }

    [Fact]
    public async Task CreateAlertAsync_ReturnsDeduplicatedExistingAlert_WhenActiveDuplicateExists()
    {
        var dbName = Guid.NewGuid().ToString();
        await using var db = new CubeTwinDbContext(CreateStrictInMemoryOptions(dbName));
        var service = new AlertService(db);

        var first = await service.CreateAlertAsync(BuildRequest("ParcelVerification:P-100"));
        var second = await service.CreateAlertAsync(BuildRequest("ParcelVerification:P-100"));

        Assert.Equal(StatusCodes.Status201Created, first.StatusCode);
        Assert.True(second.Succeeded);
        Assert.Equal(StatusCodes.Status200OK, second.StatusCode);
        Assert.True(second.Deduplicated);
        Assert.Equal(first.Data!.Id, second.Data!.Id);
        Assert.Equal(1, await db.Alerts.CountAsync());
    }

    [Fact]
    public async Task CreateAlertAsync_HandlesConcurrentUniqueViolation_WhenOwningTransaction()
    {
        var dbName = Guid.NewGuid().ToString();
        var dedupeKey = "TruckCapacity:RACE-OWNED";
        Guid? racedAlertId = null;

        var options = CreateStrictInMemoryOptions(dbName);
        await using var db = new RaceSimulatingDbContext(options, async attempt =>
        {
            if (attempt == 1)
            {
                await using var competingDb = new CubeTwinDbContext(options);
                var competingService = new AlertService(competingDb);
                var competingResult = await competingService.CreateAlertAsync(BuildRequest(dedupeKey, "Competing alert"));
                racedAlertId = competingResult.Data!.Id;

                throw new DbUpdateException(
                    "duplicate key value violates unique constraint",
                    CreatePostgresException(PostgresErrorCodes.UniqueViolation, "IX_alerts_DedupeKey_Active"));
            }
        });

        var service = new AlertService(db);
        var result = await service.CreateAlertAsync(BuildRequest(dedupeKey));

        Assert.True(result.Succeeded);
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.True(result.Deduplicated);
        Assert.Equal(racedAlertId, result.Data!.Id);
        Assert.Equal(1, await db.Alerts.CountAsync());
    }

    private static DbContextOptions<CubeTwinDbContext> CreateSavepointInMemoryOptions(string dbName) =>
        new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(dbName)
            .ReplaceService<IDbContextTransactionManager, FakeTransactionManager>()
            .Options;

    [Fact]
    public async Task CreateAlertAsync_UsesSavepointAndPreservesOuterTrackedChanges_InsideExistingTransaction()
    {
        var dbName = Guid.NewGuid().ToString();
        var dedupeKey = "TruckCapacity:RACE-EXTERNAL-TX";
        Guid? racedAlertId = null;

        var options = CreateSavepointInMemoryOptions(dbName);

        // Seed a truck first in a clean context sharing the same InMemory service provider.
        var truckId = Guid.NewGuid();
        await using (var seedDb = new CubeTwinDbContext(options))
        {
            seedDb.Trucks.Add(new Truck
            {
                Id = truckId,
                TruckCode = "TRK-SAVEPOINT",
                RegistrationNumber = "REG-SP1",
                TruckType = "Van",
                Length = 5m,
                Width = 2m,
                Height = 2m,
                MaxWeightCapacity = 1000m,
                Status = TruckStatus.Available
            });
            await seedDb.SaveChangesAsync();
        }

        await using var db = new RaceSimulatingDbContext(options, async attempt =>
        {
            if (attempt == 1)
            {
                // Simulate another connection committing the same active alert first.
                await using var competingDb = new CubeTwinDbContext(options);
                var competingService = new AlertService(competingDb);
                var competingResult = await competingService.CreateAlertAsync(BuildRequest(dedupeKey, "Winner alert"));
                racedAlertId = competingResult.Data!.Id;

                throw new DbUpdateException(
                    "duplicate key value violates unique constraint",
                    CreatePostgresException(PostgresErrorCodes.UniqueViolation, "IX_alerts_DedupeKey_Active"));
            }
        });

        await using var outerTx = await db.Database.BeginTransactionAsync();
        var fakeTx = Assert.IsType<FakeSavepointTransaction>(outerTx);

        // Caller modifies an unrelated entity in the same DbContext before calling AlertService.
        var truck = await db.Trucks.FirstAsync(t => t.Id == truckId);
        truck.Status = TruckStatus.InUse;

        var service = new AlertService(db);
        var result = await service.CreateAlertAsync(BuildRequest(dedupeKey));

        Assert.True(result.Succeeded);
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.True(result.Deduplicated);
        Assert.Equal(racedAlertId, result.Data!.Id);

        // Savepoint was created and rolled back cleanly.
        Assert.Single(fakeTx.CreatedSavepoints);
        Assert.Single(fakeTx.RolledBackSavepoints);
        Assert.Empty(fakeTx.ReleasedSavepoints);
        Assert.False(fakeTx.RolledBack);

        // Caller's tracked truck modification must still be preserved and saveable.
        Assert.Equal(EntityState.Modified, db.Entry(truck).State);
        await db.SaveChangesAsync();
        await outerTx.CommitAsync();
        Assert.True(fakeTx.Committed);

        await using var verifyDb = new CubeTwinDbContext(options);
        var updatedTruck = await verifyDb.Trucks.FirstAsync(t => t.Id == truckId);
        Assert.Equal(TruckStatus.InUse, updatedTruck.Status);
    }

    [Fact]
    public async Task CreateAlertAsync_DoesNotSwallowUnrelatedDatabaseErrors()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = CreateStrictInMemoryOptions(dbName);

        // 1. Unique violation on an unrelated constraint (e.g. AlertCode) must rethrow.
        await using (var db1 = new RaceSimulatingDbContext(options, _ =>
            throw new DbUpdateException(
                "duplicate AlertCode",
                CreatePostgresException(PostgresErrorCodes.UniqueViolation, "IX_alerts_AlertCode"))))
        {
            var service1 = new AlertService(db1);
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                service1.CreateAlertAsync(BuildRequest("TruckCapacity:UNRELATED-CONSTRAINT")));
        }

        // 2. Non-unique DB error (e.g. ForeignKeyViolation) must rethrow.
        await using (var db2 = new RaceSimulatingDbContext(options, _ =>
            throw new DbUpdateException(
                "foreign key violation",
                CreatePostgresException(PostgresErrorCodes.ForeignKeyViolation, "FK_alerts_trucks_TruckId"))))
        {
            var service2 = new AlertService(db2);
            await Assert.ThrowsAsync<DbUpdateException>(() =>
                service2.CreateAlertAsync(BuildRequest("TruckCapacity:FK-ERROR")));
        }
    }
}
