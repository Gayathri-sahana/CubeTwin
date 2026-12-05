using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.DTOs;
using CubeTwin.Api.Models;
using CubeTwin.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;
using RouteEntity = CubeTwin.Api.Models.Route;

namespace CubeTwin.Api.Tests;

public class RoutesSignalRNotificationTests
{
    private sealed class RecordingNotificationService : IControlTowerNotificationService
    {
        public List<ControlTowerUpdateEvent> Events { get; } = [];

        public Task PublishAsync(ControlTowerUpdateEvent updateEvent, CancellationToken ct = default)
        {
            Events.Add(updateEvent);
            return Task.CompletedTask;
        }
    }

    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new CubeTwinDbContext(options);
    }

    [Fact]
    public async Task RoutesController_PublishesControlTowerEvents_ForExceptionStopCompletionAndCancellation()
    {
        await using var db = CreateInMemoryDb();
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-SIG",
            RegistrationNumber = "REG-SIG",
            TruckType = "Box Truck",
            Length = 4m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 100m,
            Status = TruckStatus.Available
        };
        var parcel = new Parcel
        {
            Id = Guid.NewGuid(),
            TrackingNumber = "PKG-SIG-1",
            Destination = "Chennai",
            Length = 0.4m,
            Width = 0.3m,
            Height = 0.2m,
            Weight = 10m,
            DeliverySequence = 1,
            Status = ParcelStatus.Loading,
            TruckId = truck.TruckCode
        };
        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-SIG-1",
            RouteName = "SignalR Test Route",
            TruckId = truck.Id,
            Status = RouteStatus.InProgress,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop1 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = "Stop 1",
            Destination = "Chennai",
            SequenceNumber = 1,
            Status = RouteStopStatus.Arrived
        };
        var stop2 = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = "Stop 2",
            Destination = "Madurai",
            SequenceNumber = 2,
            Status = RouteStopStatus.Pending
        };
        db.Trucks.Add(truck);
        db.Parcels.Add(parcel);
        db.Routes.Add(route);
        db.RouteStops.AddRange(stop1, stop2);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop1.Id,
            ParcelId = parcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var alerts = new AlertService(db);
        var notifier = new RecordingNotificationService();
        var controller = new RoutesController(db, alerts, notifier);

        // 1. Report delivery exception -> publishes ParcelDeliveryException
        await controller.ReportDeliveryException(
            route.Id, stop1.Id, parcel.Id,
            new ReportDeliveryExceptionRequest { Reason = "Gate locked", ActorDisplayName = "Driver 1" });

        // 2. Complete stop 1 -> publishes RouteStopCompleted
        await controller.UpdateStop(route.Id, stop1.Id, new UpdateRouteStopRequest
        {
            StopName = stop1.StopName,
            Destination = stop1.Destination,
            SequenceNumber = 1,
            Status = RouteStopStatus.Completed
        });

        // 3. Cancel route -> publishes RouteCancelled
        await controller.Update(route.Id, new UpdateRouteRequest
        {
            RouteCode = route.RouteCode,
            RouteName = route.RouteName,
            TruckId = route.TruckId,
            Status = RouteStatus.Cancelled
        });

        Assert.Equal(3, notifier.Events.Count);
        Assert.Equal("ParcelDeliveryException", notifier.Events[0].EventType);
        Assert.Equal("RouteStopCompleted", notifier.Events[1].EventType);
        Assert.Equal("RouteCancelled", notifier.Events[2].EventType);
    }
}
