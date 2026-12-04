using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Hubs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CubeTwin.Api.Tests;

public class ControlTowerNotificationTests
{
    private sealed class RecordingNotificationService : IControlTowerNotificationService
    {
        public List<ControlTowerUpdateEvent> Events { get; } = new();

        public Task PublishAsync(ControlTowerUpdateEvent update, CancellationToken ct = default)
        {
            Events.Add(update);
            return Task.CompletedTask;
        }
    }

    private sealed class StubHubContext(IClientProxy proxy) : IHubContext<ControlTowerHub>
    {
        public IHubClients Clients { get; } = new StubHubClients(proxy);
        public IGroupManager Groups => throw new NotImplementedException();
    }

    private sealed class StubHubClients(IClientProxy allProxy) : IHubClients
    {
        public IClientProxy All => allProxy;
        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => allProxy;
        public IClientProxy Client(string connectionId) => allProxy;
        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => allProxy;
        public IClientProxy Group(string groupName) => allProxy;
        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => allProxy;
        public IClientProxy Groups(IReadOnlyList<string> groupNames) => allProxy;
        public IClientProxy User(string userId) => allProxy;
        public IClientProxy Users(IReadOnlyList<string> userIds) => allProxy;
    }

    private sealed class RecordingClientProxy(bool shouldThrow = false) : IClientProxy
    {
        public List<(string Method, object?[] Args)> Calls { get; } = new();

        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            if (shouldThrow)
                throw new InvalidOperationException("Simulated SignalR transport failure");

            Calls.Add((method, args));
            return Task.CompletedTask;
        }
    }

    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new CubeTwinDbContext(options);
    }

    [Fact]
    public async Task NotificationService_PublishesOperationalUpdatePayloadAndSwallowsTransportErrors()
    {
        var okProxy = new RecordingClientProxy();
        var service = new ControlTowerNotificationService(
            new StubHubContext(okProxy),
            NullLogger<ControlTowerNotificationService>.Instance);

        var id = Guid.NewGuid();
        var evt = new ControlTowerUpdateEvent("ParcelCreated", "Parcel", id, "Parcel created", DateTime.UtcNow);
        await service.PublishAsync(evt);

        var call = Assert.Single(okProxy.Calls);
        Assert.Equal(ControlTowerNotificationService.EventName, call.Method);
        var payload = Assert.IsType<ControlTowerUpdateEvent>(call.Args[0]);
        Assert.Equal("ParcelCreated", payload.EventType);
        Assert.Equal("Parcel", payload.EntityType);
        Assert.Equal(id, payload.EntityId);

        // Failing transport must not throw and break callers
        var failingService = new ControlTowerNotificationService(
            new StubHubContext(new RecordingClientProxy(shouldThrow: true)),
            NullLogger<ControlTowerNotificationService>.Instance);
        await failingService.PublishAsync(evt);
    }

    [Fact]
    public async Task ParcelsAndTrucksAndLoadPlans_PublishOnlyOnSuccess_NeverOnFailure()
    {
        await using var db = CreateInMemoryDb();
        var recorder = new RecordingNotificationService();

        var trucksController = new TrucksController(db, recorder);
        var parcelsController = new ParcelsController(db, recorder);

        // 1. Successful truck creation -> 1 event
        await trucksController.Create(new CreateTruckRequest
        {
            TruckCode = "TRK-SIG-1",
            RegistrationNumber = "MH-01-SIG1",
            TruckType = "Box Truck",
            LengthM = 5m,
            WidthM = 2m,
            HeightM = 2m,
            MaxWeightCapacityKg = 100m,
            Status = TruckStatus.Available
        });
        Assert.Single(recorder.Events);
        Assert.Equal("TruckCreated", recorder.Events[0].EventType);

        // 2. Duplicate truck creation -> fails, NO new event
        await trucksController.Create(new CreateTruckRequest
        {
            TruckCode = "TRK-SIG-1",
            RegistrationNumber = "MH-01-SIG2",
            TruckType = "Box Truck",
            LengthM = 5m,
            WidthM = 2m,
            HeightM = 2m,
            MaxWeightCapacityKg = 100m,
            Status = TruckStatus.Available
        });
        Assert.Single(recorder.Events);

        // 3. Successful parcel creation -> 2nd event
        await parcelsController.Create(new CreateParcelRequest
        {
            TrackingNumber = "SIG-P1",
            Destination = "Mumbai",
            LengthM = 0.4m,
            WidthM = 0.3m,
            HeightM = 0.2m,
            WeightKg = 10m,
            DeliverySequence = 1,
            Fragile = false,
            Status = ParcelStatus.Received,
            TruckId = null
        });
        Assert.Equal(2, recorder.Events.Count);
        Assert.Equal("ParcelCreated", recorder.Events[1].EventType);

        // 4. Preview-only load plan -> does NOT persist, NO event
        var loadPlanService = new LoadPlanService(db, new ExtremePointPackingService(), recorder);
        var truck = await db.Trucks.SingleAsync();
        var parcel = await db.Parcels.SingleAsync();
        await loadPlanService.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [parcel.Id],
            SaveAsDraft = false
        });
        Assert.Equal(2, recorder.Events.Count);

        // 5. Draft + Confirm -> 2 more events
        var draft = await loadPlanService.GenerateAsync(new GenerateLoadPlanRequest
        {
            TruckId = truck.Id,
            ParcelIds = [parcel.Id],
            SaveAsDraft = true
        });
        Assert.Equal(3, recorder.Events.Count);
        Assert.Equal("LoadingPlanCreated", recorder.Events[2].EventType);

        await loadPlanService.ConfirmAsync(draft.Id!.Value);
        Assert.Equal(4, recorder.Events.Count);
        Assert.Equal("LoadingPlanConfirmed", recorder.Events[3].EventType);

        // 6. Delete confirmed plan -> fails (throws), NO new event
        await Assert.ThrowsAsync<LoadPlanConflictException>(() => loadPlanService.DeleteAsync(draft.Id!.Value));
        Assert.Equal(4, recorder.Events.Count);
    }
}
