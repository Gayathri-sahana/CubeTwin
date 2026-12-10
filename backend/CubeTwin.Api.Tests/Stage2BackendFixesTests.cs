using System.Security.Claims;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Hubs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CubeTwin.Api.Tests;

public class Stage2BackendFixesTests
{
    private sealed class GroupRecordingNotifier : IControlTowerNotificationService
    {
        public List<(string Group, ControlTowerUpdateEvent Event)> Published { get; } = [];

        public Task PublishAsync(ControlTowerUpdateEvent update, CancellationToken ct = default)
        {
            Published.Add((ControlTowerHub.OperationsAllGroup, update));
            return Task.CompletedTask;
        }

        public Task PublishToGroupAsync(string groupName, ControlTowerUpdateEvent update, CancellationToken ct = default)
        {
            Published.Add((groupName, update));
            return Task.CompletedTask;
        }
    }

    private sealed class StubDbContextTransaction : IDbContextTransaction
    {
        public Guid TransactionId { get; } = Guid.NewGuid();
        public void Commit() { }
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Rollback() { }
        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class OuterTransactionDatabaseFacade : DatabaseFacade
    {
        private readonly IDbContextTransaction _activeTransaction = new StubDbContextTransaction();

        public OuterTransactionDatabaseFacade(DbContext context) : base(context) { }

        public override IDbContextTransaction? CurrentTransaction => _activeTransaction;
    }

    private sealed class OuterTransactionDbContext : CubeTwinDbContext
    {
        private readonly OuterTransactionDatabaseFacade _facade;

        public OuterTransactionDbContext(DbContextOptions<CubeTwinDbContext> options) : base(options)
        {
            _facade = new OuterTransactionDatabaseFacade(this);
        }

        public override DatabaseFacade Database => _facade;
    }

    private static AlertsController BuildAlertsController(IAlertService alerts, ClaimsPrincipal principal) =>
        new(alerts)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = principal }
            }
        };

    private static NotificationsController BuildNotificationsController(IAlertService alerts, ClaimsPrincipal principal) =>
        new(alerts)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = principal }
            }
        };

    // ---- B2: Legacy role rejection & default routing cleanup ----

    [Fact]
    public async Task LegacyRoles_AreRejectedInCreateAssignEscalateAndNotifications_AndRemovedFromDefaults()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var admin = await Stage2ATestHost.SeedUserAsync(scope, "adm-b2@example.test", AppRole.Administrator);
        var adminNotifCtrl = BuildNotificationsController(alerts, await factory.CreateAsync(admin));

        // 1. Default routing for ParcelDeliveryException, RouteCancelledAfterDispatch, RouteStopSkipped
        // must route ONLY to OperationsSupervisor (no orphaned Dispatcher duplicates).
        foreach (var alertType in new[]
        {
            AlertType.ParcelDeliveryException,
            AlertType.RouteCancelledAfterDispatch,
            AlertType.RouteStopSkipped
        })
        {
            var res = await alerts.CreateAlertAsync(new CreateAlertRequest
            {
                Category = AlertCategory.Route,
                AlertType = alertType,
                Severity = AlertSeverity.High,
                Title = $"Test {alertType}",
                Message = "Testing default recipients.",
                DedupeKey = $"B2Test:{alertType}:{Guid.NewGuid():N}"
            });

            Assert.True(res.Succeeded);
            var role = Assert.Single(res.Data!.RecipientRoles);
            Assert.Equal(UserRole.OperationsSupervisor, role);

            var notifs = await db.AlertNotifications.AsNoTracking()
                .Where(n => n.AlertId == res.Data.Id)
                .ToListAsync();
            Assert.Single(notifs);
            Assert.Equal(UserRole.OperationsSupervisor, notifs[0].RecipientRole);
        }

        // 2. Explicit Dispatcher or ManagementViewer targets rejected with 400 Validation
        foreach (var legacyRole in new[] { UserRole.Dispatcher, UserRole.ManagementViewer })
        {
            var createLegacy = await alerts.CreateAlertAsync(new CreateAlertRequest
            {
                Category = AlertCategory.System,
                AlertType = AlertType.ParcelProcessingFailed,
                Severity = AlertSeverity.Medium,
                Title = "Legacy target",
                Message = "Should fail.",
                RecipientRoles = [legacyRole]
            });
            Assert.False(createLegacy.Succeeded);
            Assert.Equal(StatusCodes.Status400BadRequest, createLegacy.StatusCode);

            var validAlert = (await alerts.CreateAlertAsync(new CreateAlertRequest
            {
                Category = AlertCategory.Parcel,
                AlertType = AlertType.IncompleteParcelInformation,
                Severity = AlertSeverity.Medium,
                Title = "Valid alert",
                Message = "Used for assign/escalate check.",
                DedupeKey = $"B2Valid:{Guid.NewGuid():N}"
            })).Data!;

            var assignLegacy = await alerts.AssignAsync(validAlert.Id, new AssignAlertRequest
            {
                AssignedToRole = legacyRole,
                ActorRole = UserRole.OperationsSupervisor
            });
            Assert.False(assignLegacy.Succeeded);
            Assert.Equal(StatusCodes.Status400BadRequest, assignLegacy.StatusCode);

            var escalateLegacy = await alerts.EscalateAsync(validAlert.Id, new EscalateAlertRequest
            {
                EscalateToRole = legacyRole,
                ActorRole = UserRole.OperationsSupervisor
            });
            Assert.False(escalateLegacy.Succeeded);
            Assert.Equal(StatusCodes.Status400BadRequest, escalateLegacy.StatusCode);

            // Obsolete notification role filter rejected with 400 BadRequest
            var notifFilterRes = await adminNotifCtrl.GetAll(new NotificationQueryParameters { Role = legacyRole }, default);
            Assert.IsType<BadRequestObjectResult>(notifFilterRes.Result);
        }
    }

    // ---- B2: Operator restrictions on all four AlertsController read endpoints ----

    [Fact]
    public async Task Operator_CannotAccessSystemAdministratorOnlyAlerts_WhileAdminAndSupervisorAccessPreserved()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var admin = await Stage2ATestHost.SeedUserAsync(scope, "adm-scope@example.test", AppRole.Administrator);
        var sup = await Stage2ATestHost.SeedUserAsync(scope, "sup-scope@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);
        var op = await Stage2ATestHost.SeedUserAsync(scope, "op-scope@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);

        var adminCtrl = BuildAlertsController(alerts, await factory.CreateAsync(admin));
        var supCtrl = BuildAlertsController(alerts, await factory.CreateAsync(sup));
        var opCtrl = BuildAlertsController(alerts, await factory.CreateAsync(op));

        // Seed 1 Admin-only alert and 1 shared [WarehouseOperator, SystemAdministrator] alert
        var adminOnly = (await alerts.CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.System,
            AlertType = AlertType.ParcelProcessingFailed,
            Severity = AlertSeverity.Critical,
            Title = "Admin-only system alert",
            Message = "Restricted to administrators.",
            RecipientRoles = [UserRole.SystemAdministrator],
            DedupeKey = $"AdminOnly:{Guid.NewGuid():N}"
        })).Data!;

        var sharedAlert = (await alerts.CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.System,
            AlertType = AlertType.ParcelProcessingFailed,
            Severity = AlertSeverity.High,
            Title = "Shared operator + admin alert",
            Message = "Visible to operators and admins.",
            IsTechnicalFailure = true,
            DedupeKey = $"Shared:{Guid.NewGuid():N}"
        })).Data!;

        // 1. Operator GET /api/alerts (list) excludes Admin-only alert, keeps shared alert
        var opList = (await opCtrl.GetAll(new AlertQueryParameters(), default)).Value!;
        Assert.DoesNotContain(opList.Items, i => i.Id == adminOnly.Id);
        Assert.Contains(opList.Items, i => i.Id == sharedAlert.Id);

        // Operator GET /api/alerts?recipientRole=SystemAdministrator -> 403 Forbidden
        var opFilterAdmin = Assert.IsType<ObjectResult>(
            (await opCtrl.GetAll(new AlertQueryParameters { RecipientRole = UserRole.SystemAdministrator }, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, opFilterAdmin.StatusCode);

        // 2. Operator GET /api/alerts/summary excludes Admin-only alert; ?role=SystemAdministrator -> 403 Forbidden
        var opSummary = (await opCtrl.GetSummary(null, default)).Value!;
        Assert.Equal(1, opSummary.TotalCount);
        var opAdminSummary = Assert.IsType<ObjectResult>(
            (await opCtrl.GetSummary(UserRole.SystemAdministrator, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, opAdminSummary.StatusCode);

        // 3. Operator GET /api/alerts/{id} -> 403 Forbidden on Admin-only, 200 OK on shared
        var opDetailAdminOnly = Assert.IsType<ObjectResult>((await opCtrl.GetById(adminOnly.Id, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, opDetailAdminOnly.StatusCode);
        Assert.IsType<OkObjectResult>((await opCtrl.GetById(sharedAlert.Id, default)).Result);

        // 4. Operator GET /api/alerts/{id}/history -> 403 Forbidden on Admin-only, 200 OK on shared
        var opHistoryAdminOnly = Assert.IsType<ObjectResult>((await opCtrl.GetHistory(adminOnly.Id, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, opHistoryAdminOnly.StatusCode);
        Assert.IsType<OkObjectResult>((await opCtrl.GetHistory(sharedAlert.Id, default)).Result);

        // 5. Administrator and Supervisor retain full access to both alerts
        Assert.Equal(2, (await adminCtrl.GetAll(new AlertQueryParameters(), default)).Value!.TotalCount);
        Assert.Equal(2, (await adminCtrl.GetSummary(null, default)).Value!.TotalCount);
        Assert.IsType<OkObjectResult>((await adminCtrl.GetById(adminOnly.Id, default)).Result);
        Assert.IsType<OkObjectResult>((await adminCtrl.GetHistory(adminOnly.Id, default)).Result);

        Assert.Equal(2, (await supCtrl.GetAll(new AlertQueryParameters(), default)).Value!.TotalCount);
        Assert.IsType<OkObjectResult>((await supCtrl.GetById(adminOnly.Id, default)).Result);
        Assert.IsType<OkObjectResult>((await supCtrl.GetHistory(adminOnly.Id, default)).Result);
    }

    // ---- B6: Consistent Driver -> Truck lock ordering ----

    [Fact]
    public async Task DriverService_AssignAndSetTruckDriver_WorkConsistently_AndUseDriversThenTrucksLockOrder()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var driverService = new DriverService(db);

        var d1 = Stage2ATestHost.SeedDriver(scope, active: true);
        var d2 = Stage2ATestHost.SeedDriver(scope, active: true);
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-B6-01",
            RegistrationNumber = "TN-66-6001",
            TruckType = "Box Truck",
            Length = 6m,
            Width = 2.4m,
            Height = 2.4m,
            MaxWeightCapacity = 1500m,
            Status = TruckStatus.Available
        };
        db.Trucks.Add(truck);
        await db.SaveChangesAsync();

        var assignRes = await driverService.AssignAsync(d1.Id, truck.Id);
        Assert.True(assignRes.Succeeded);
        Assert.Equal(d1.Id, assignRes.Value!.DriverId);

        var swapRes = await driverService.SetTruckDriverAsync(truck.Id, d2.Id);
        Assert.True(swapRes.Succeeded);
        Assert.Equal(d2.Id, swapRes.Value!.DriverId);

        // Verify canonical lock ordering in DriverService.cs source: both AssignAsync and SetTruckDriverAsync
        // lock drivers BEFORE trucks (prevents AB-BA deadlock on PostgreSQL).
        var driverServicePath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "CubeTwin.Api", "Services", "DriverService.cs"));
        var source = await File.ReadAllTextAsync(driverServicePath);

        static void AssertDriversLockedBeforeTrucks(string methodSource)
        {
            var drvIdx = methodSource.IndexOf("SELECT 1 FROM drivers", StringComparison.Ordinal);
            var trkIdx = methodSource.IndexOf("SELECT 1 FROM trucks", StringComparison.Ordinal);
            Assert.True(drvIdx >= 0 && trkIdx > drvIdx, "Expected drivers FOR UPDATE lock to be acquired before trucks FOR UPDATE lock.");
        }

        var assignStart = source.IndexOf("public async Task<DriverServiceResult<DriverAssignmentHistoryResponse>> AssignAsync(", StringComparison.Ordinal);
        var setStart = source.IndexOf("public async Task<DriverServiceResult<TruckAssignedDriverResponse>> SetTruckDriverAsync(", StringComparison.Ordinal);
        var releaseStart = source.IndexOf("public async Task<DriverServiceResult<DriverAssignmentHistoryResponse>> ReleaseAssignmentAsync(", StringComparison.Ordinal);

        Assert.True(assignStart >= 0 && setStart > assignStart && releaseStart > setStart);
        AssertDriversLockedBeforeTrucks(source[assignStart..setStart]);
        AssertDriversLockedBeforeTrucks(source[setStart..releaseStart]);
    }

    // ---- B7: Driver.IsActive false/true persistence and EF metadata ----

    [Fact]
    public async Task Driver_IsActive_UsesValueGeneratedNever_AndPersistsExplicitFalseAndTrue()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();

        // 1. Verify EF Core metadata configures ValueGenerated.Never so false is never omitted on INSERT
        var driverEntity = db.Model.FindEntityType(typeof(Driver))!;
        var isActiveProp = driverEntity.FindProperty(nameof(Driver.IsActive))!;
        Assert.Equal(ValueGenerated.Never, isActiveProp.ValueGenerated);

        // 2. Verify DriverService.CreateAsync persists explicit false AND explicit true
        var driverService = new DriverService(db);
        var inactiveRes = await driverService.CreateAsync(new CreateDriverRequest(
            FullName: "Inactive Driver",
            PhoneNumber: "9000000001",
            DrivingLicenceNumber: "TN-01-INACT-01",
            LicenceExpiryDate: DateOnly.FromDateTime(DateTime.UtcNow.AddYears(2)),
            IsActive: false));
        Assert.True(inactiveRes.Succeeded);
        Assert.False(inactiveRes.Value!.IsActive);
        Assert.False((await db.Drivers.AsNoTracking().SingleAsync(d => d.Id == inactiveRes.Value.Id)).IsActive);

        var activeRes = await driverService.CreateAsync(new CreateDriverRequest(
            FullName: "Active Driver",
            PhoneNumber: "9000000002",
            DrivingLicenceNumber: "TN-01-ACT-02",
            LicenceExpiryDate: DateOnly.FromDateTime(DateTime.UtcNow.AddYears(2)),
            IsActive: true));
        Assert.True(activeRes.Succeeded);
        Assert.True(activeRes.Value!.IsActive);
        Assert.True((await db.Drivers.AsNoTracking().SingleAsync(d => d.Id == activeRes.Value.Id)).IsActive);
    }

    // ---- B8: AlertService SignalR standalone events, failure suppression, nested suppression & admin-only routing ----

    [Fact]
    public async Task AlertService_PublishesStandaloneLifecycleEvents_SuppressesFailedAndNested_AndRoutesAdminOnlyToAdminsGroup()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        await using var db = new CubeTwinDbContext(options);
        var notifier = new GroupRecordingNotifier();
        var service = new AlertService(db, notifier);

        // 1. Standalone operational alert lifecycle publishes all expected events to OperationsAllGroup
        var created = await service.CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.Parcel,
            AlertType = AlertType.IncompleteParcelInformation,
            Severity = AlertSeverity.Medium,
            Title = "Lifecycle test",
            Message = "Testing SignalR lifecycle.",
            DedupeKey = $"B8-Life:{Guid.NewGuid():N}"
        });
        Assert.True(created.Succeeded);
        var alertId = created.Data!.Id;

        Assert.True((await service.AcknowledgeAsync(alertId, new AlertActionRequest { ActorRole = UserRole.WarehouseOperator })).Succeeded);
        Assert.True((await service.AssignAsync(alertId, new AssignAlertRequest { AssignedToRole = UserRole.WarehouseOperator, ActorRole = UserRole.OperationsSupervisor })).Succeeded);
        Assert.True((await service.ReassignAsync(alertId, new AssignAlertRequest { AssignedToRole = UserRole.OperationsSupervisor, ActorRole = UserRole.OperationsSupervisor })).Succeeded);
        Assert.True((await service.StartAsync(alertId, new AlertActionRequest { ActorRole = UserRole.OperationsSupervisor })).Succeeded);
        Assert.True((await service.EscalateAsync(alertId, new EscalateAlertRequest { EscalateToRole = UserRole.SystemAdministrator, ActorRole = UserRole.OperationsSupervisor })).Succeeded);
        Assert.True((await service.ResolveAsync(alertId, new ResolveAlertRequest { ResolutionNotes = "Fixed", ActorRole = UserRole.OperationsSupervisor })).Succeeded);

        var publishedTypes = notifier.Published.Select(p => p.Event.EventType).ToList();
        Assert.Equal(
            ["AlertCreated", "AlertAcknowledged", "AlertAssigned", "AlertReassigned", "AlertStarted", "AlertEscalated", "AlertResolved"],
            publishedTypes);
        Assert.All(notifier.Published, p => Assert.Equal(ControlTowerHub.OperationsAllGroup, p.Group));

        // 2. Failed transitions publish NO events
        notifier.Published.Clear();
        var failAck = await service.AcknowledgeAsync(alertId, new AlertActionRequest { ActorRole = UserRole.OperationsSupervisor });
        Assert.False(failAck.Succeeded);
        var failResolve = await service.ResolveAsync(alertId, new ResolveAlertRequest { ResolutionNotes = "Again", ActorRole = UserRole.OperationsSupervisor });
        Assert.False(failResolve.Succeeded);
        Assert.Empty(notifier.Published);

        // 3. Admin-only alert publishes strictly to ControlTowerHub.AdminsGroup (never OperationsAllGroup)
        var adminCreated = await service.CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.System,
            AlertType = AlertType.ParcelProcessingFailed,
            Severity = AlertSeverity.Critical,
            Title = "Secret admin alert",
            Message = "Admin eyes only.",
            RecipientRoles = [UserRole.SystemAdministrator],
            DedupeKey = $"B8-AdminOnly:{Guid.NewGuid():N}"
        });
        Assert.True(adminCreated.Succeeded);
        var adminEvent = Assert.Single(notifier.Published);
        Assert.Equal(ControlTowerHub.AdminsGroup, adminEvent.Group);
        Assert.Equal("AlertCreated", adminEvent.Event.EventType);

        // Dismiss admin-only alert -> also routes strictly to AdminsGroup
        notifier.Published.Clear();
        Assert.True((await service.DismissAsync(adminCreated.Data!.Id, new DismissAlertRequest
        {
            DismissalReason = "False positive",
            ActorRole = UserRole.SystemAdministrator
        })).Succeeded);
        var dismissEvent = Assert.Single(notifier.Published);
        Assert.Equal(ControlTowerHub.AdminsGroup, dismissEvent.Group);
        Assert.Equal("AlertDismissed", dismissEvent.Event.EventType);

        // 4. Nested call inside an outer transaction (CurrentTransaction != null) publishes NO premature/duplicate event
        // across CreateAlertAsync, AcknowledgeAsync, and ResolveAsync
        notifier.Published.Clear();
        await using var outerTxDb = new OuterTransactionDbContext(options);
        var nestedService = new AlertService(outerTxDb, notifier);
        var nestedCreated = await nestedService.CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.Route,
            AlertType = AlertType.RouteStopSkipped,
            Severity = AlertSeverity.Medium,
            Title = "Nested alert",
            Message = "Created inside outer transaction.",
            DedupeKey = $"B8-Nested:{Guid.NewGuid():N}"
        });
        Assert.True(nestedCreated.Succeeded);
        Assert.True((await nestedService.AcknowledgeAsync(nestedCreated.Data!.Id, new AlertActionRequest { ActorRole = UserRole.OperationsSupervisor })).Succeeded);
        Assert.True((await nestedService.ResolveAsync(nestedCreated.Data.Id, new ResolveAlertRequest { ResolutionNotes = "Nested resolve", ActorRole = UserRole.OperationsSupervisor })).Succeeded);
        Assert.Empty(notifier.Published);

        // 5. Deduplicated CreateAlertAsync (existing active DedupeKey) publishes ZERO SignalR events
        var dedupeKey = $"B8-Dedupe:{Guid.NewGuid():N}";
        notifier.Published.Clear();
        var first = await service.CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.Parcel,
            AlertType = AlertType.IncompleteParcelInformation,
            Severity = AlertSeverity.Medium,
            Title = "First dedupe alert",
            Message = "Initial alert.",
            DedupeKey = dedupeKey
        });
        Assert.True(first.Succeeded);
        Assert.Single(notifier.Published);

        notifier.Published.Clear();
        var duplicate = await service.CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.Parcel,
            AlertType = AlertType.IncompleteParcelInformation,
            Severity = AlertSeverity.Medium,
            Title = "Duplicate dedupe alert",
            Message = "Should deduplicate without SignalR.",
            DedupeKey = dedupeKey
        });
        Assert.True(duplicate.Succeeded);
        Assert.True(duplicate.Deduplicated);
        Assert.Empty(notifier.Published);
    }

    // ---- Stage 2 Hardening Regression Tests ----

    [Fact]
    public async Task Operator_Receives403WhenMutatingAdminOnlyAlert_WhileAdminAndSupervisorRetainAccess()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CubeTwinDbContext>();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var admin = await Stage2ATestHost.SeedUserAsync(scope, "adm-mut@example.test", AppRole.Administrator);
        var sup = await Stage2ATestHost.SeedUserAsync(scope, "sup-mut@example.test", AppRole.OperationsStaff, OperationsDesignation.Supervisor);
        var op = await Stage2ATestHost.SeedUserAsync(scope, "op-mut@example.test", AppRole.OperationsStaff, OperationsDesignation.Operator);

        var adminCtrl = BuildAlertsController(alerts, await factory.CreateAsync(admin));
        var supCtrl = BuildAlertsController(alerts, await factory.CreateAsync(sup));
        var opCtrl = BuildAlertsController(alerts, await factory.CreateAsync(op));

        var adminOnly = (await alerts.CreateAlertAsync(new CreateAlertRequest
        {
            Category = AlertCategory.System,
            AlertType = AlertType.ParcelProcessingFailed,
            Severity = AlertSeverity.Critical,
            Title = "Admin-only mutation test",
            Message = "Operators must not mutate this.",
            RecipientRoles = [UserRole.SystemAdministrator],
            DedupeKey = $"AdminMut:{Guid.NewGuid():N}"
        })).Data!;

        // Operator receives 403 Forbidden on Acknowledge, Start, and Resolve (even if spoofing ActorRole)
        var opAck = Assert.IsType<ObjectResult>((await opCtrl.Acknowledge(
            adminOnly.Id, new AlertActionRequest { ActorRole = UserRole.SystemAdministrator }, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, opAck.StatusCode);

        var opStart = Assert.IsType<ObjectResult>((await opCtrl.Start(
            adminOnly.Id, new AlertActionRequest { ActorRole = UserRole.OperationsSupervisor }, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, opStart.StatusCode);

        var opResolve = Assert.IsType<ObjectResult>((await opCtrl.Resolve(
            adminOnly.Id, new ResolveAlertRequest { ResolutionNotes = "Attempt", ActorRole = UserRole.SystemAdministrator }, default)).Result);
        Assert.Equal(StatusCodes.Status403Forbidden, opResolve.StatusCode);

        // Alert remains untouched (Status == New)
        Assert.Equal(AlertStatus.New, (await db.Alerts.AsNoTracking().SingleAsync(a => a.Id == adminOnly.Id)).Status);

        // Supervisor and Administrator retain permitted mutation access
        Assert.IsType<OkObjectResult>((await supCtrl.Acknowledge(adminOnly.Id, new AlertActionRequest(), default)).Result);
        Assert.IsType<OkObjectResult>((await supCtrl.Start(adminOnly.Id, new AlertActionRequest(), default)).Result);
        Assert.IsType<OkObjectResult>((await adminCtrl.Resolve(adminOnly.Id, new ResolveAlertRequest { ResolutionNotes = "Resolved by admin" }, default)).Result);
        Assert.Equal(AlertStatus.Resolved, (await db.Alerts.AsNoTracking().SingleAsync(a => a.Id == adminOnly.Id)).Status);
    }

    [Fact]
    public async Task AlertsController_Returns400ForObsoleteLegacyRoleQueryFilters()
    {
        using var sp = Stage2CTestHost.Build();
        using var scope = sp.CreateScope();
        var alerts = scope.ServiceProvider.GetRequiredService<IAlertService>();
        var factory = scope.ServiceProvider.GetRequiredService<IUserClaimsPrincipalFactory<ApplicationUser>>();

        var admin = await Stage2ATestHost.SeedUserAsync(scope, "adm-obs@example.test", AppRole.Administrator);
        var adminCtrl = BuildAlertsController(alerts, await factory.CreateAsync(admin));

        foreach (var legacyRole in new[] { UserRole.Dispatcher, UserRole.ManagementViewer })
        {
            Assert.IsType<BadRequestObjectResult>(
                (await adminCtrl.GetAll(new AlertQueryParameters { RecipientRole = legacyRole }, default)).Result);
            Assert.IsType<BadRequestObjectResult>(
                (await adminCtrl.GetAll(new AlertQueryParameters { AssignedToRole = legacyRole }, default)).Result);
            Assert.IsType<BadRequestObjectResult>(
                (await adminCtrl.GetSummary(legacyRole, default)).Result);
        }
    }

    [Fact]
    public async Task DriverService_DeactivateAsync_LocksDriverRowBeforeCheckingAssignments_WithoutLockingTrucks()
    {
        var driverServicePath = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "CubeTwin.Api", "Services", "DriverService.cs"));
        var source = await File.ReadAllTextAsync(driverServicePath);

        var deactivateStart = source.IndexOf("public async Task<DriverServiceResult<DriverSummaryResponse>> DeactivateAsync(", StringComparison.Ordinal);
        var historyStart = source.IndexOf("public async Task<IReadOnlyList<DriverAssignmentHistoryResponse>> GetAssignmentHistoryAsync(", StringComparison.Ordinal);
        Assert.True(deactivateStart >= 0 && historyStart > deactivateStart);

        var methodSource = source[deactivateStart..historyStart];
        var lockIdx = methodSource.IndexOf("SELECT 1 FROM drivers WHERE \\\"Id\\\" = {0} FOR UPDATE", StringComparison.Ordinal);
        var assignmentsIdx = methodSource.IndexOf("_db.DriverAssignments", StringComparison.Ordinal);
        var truckLockIdx = methodSource.IndexOf("SELECT 1 FROM trucks", StringComparison.Ordinal);

        Assert.True(lockIdx >= 0 && assignmentsIdx > lockIdx, "Expected DeactivateAsync to lock drivers row before checking active DriverAssignments.");
        Assert.Equal(-1, truckLockIdx);
    }
}
