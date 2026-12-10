using System.Reflection;
using System.Security.Claims;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.Models;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using RouteEntity = CubeTwin.Api.Models.Route;

namespace CubeTwin.Api.Tests;

public class ParcelDeletionRulesTests
{
    private static CubeTwinDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new CubeTwinDbContext(options);
    }

    private static ClaimsPrincipal CreatePrincipal(AppRole role, OperationsDesignation? designation = null)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new(ClaimTypes.Role, role.ToString())
        };
        if (designation.HasValue)
            claims.Add(new Claim(CubeTwinClaimTypes.Designation, designation.Value.ToString()));
        if (role == AppRole.Driver)
            claims.Add(new Claim(CubeTwinClaimTypes.DriverId, Guid.NewGuid().ToString()));

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Identity.Application"));
    }

    private static ParcelsController CreateController(CubeTwinDbContext db, ClaimsPrincipal user)
    {
        return new ParcelsController(db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = user }
            }
        };
    }

    private static Parcel CreateParcel(string trackingNumber, ParcelStatus status) => new()
    {
        Id = Guid.NewGuid(),
        TrackingNumber = trackingNumber,
        Destination = "Chennai",
        Length = 0.4m,
        Width = 0.3m,
        Height = 0.2m,
        Weight = 5m,
        DeliverySequence = 1,
        Status = status
    };

    [Fact]
    public async Task Supervisor_CanDelete_UnassignedReceivedParcel()
    {
        await using var db = CreateInMemoryDb();
        var parcel = CreateParcel("PKG-DEL-RCV-1", ParcelStatus.Received);
        db.Parcels.Add(parcel);
        await db.SaveChangesAsync();

        var controller = CreateController(
            db, CreatePrincipal(AppRole.OperationsStaff, OperationsDesignation.Supervisor));

        var result = await controller.Delete(parcel.Id);

        Assert.IsType<NoContentResult>(result);
        Assert.False(await db.Parcels.AnyAsync(p => p.Id == parcel.Id));
    }

    [Fact]
    public async Task Supervisor_CannotDelete_ReceivedParcelAssignedToRouteStop()
    {
        await using var db = CreateInMemoryDb();
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-DEL-1",
            RegistrationNumber = "REG-DEL-1",
            TruckType = "Box Truck",
            Length = 4m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 1000m,
            Status = TruckStatus.Available
        };
        var route = new RouteEntity
        {
            Id = Guid.NewGuid(),
            RouteCode = "RT-DEL-1",
            RouteName = "Route Del 1",
            TruckId = truck.Id,
            Status = RouteStatus.Planned,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };
        var stop = new RouteStop
        {
            Id = Guid.NewGuid(),
            RouteId = route.Id,
            StopName = "Stop 1",
            Destination = "Chennai",
            SequenceNumber = 1,
            Status = RouteStopStatus.Pending
        };
        var parcel = CreateParcel("PKG-DEL-ROUTE-1", ParcelStatus.Received);
        db.Trucks.Add(truck);
        db.Routes.Add(route);
        db.RouteStops.Add(stop);
        db.Parcels.Add(parcel);
        db.RouteStopParcels.Add(new RouteStopParcel
        {
            Id = Guid.NewGuid(),
            RouteStopId = stop.Id,
            ParcelId = parcel.Id,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync();

        var controller = CreateController(
            db, CreatePrincipal(AppRole.OperationsStaff, OperationsDesignation.Supervisor));

        var result = await controller.Delete(parcel.Id);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Contains("route stop", problem.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.True(await db.Parcels.AnyAsync(p => p.Id == parcel.Id));
        Assert.True(await db.RouteStopParcels.AnyAsync(sp => sp.ParcelId == parcel.Id));
    }

    [Theory]
    [InlineData(ParcelStatus.Sorted)]
    [InlineData(ParcelStatus.Loading)]
    [InlineData(ParcelStatus.Loaded)]
    [InlineData(ParcelStatus.Delivered)]
    [InlineData(ParcelStatus.Exception)]
    public async Task Supervisor_CannotDelete_NonReceivedParcelStatuses(ParcelStatus status)
    {
        await using var db = CreateInMemoryDb();
        var parcel = CreateParcel($"PKG-DEL-{status}", status);
        db.Parcels.Add(parcel);
        await db.SaveChangesAsync();

        var controller = CreateController(
            db, CreatePrincipal(AppRole.OperationsStaff, OperationsDesignation.Supervisor));

        var result = await controller.Delete(parcel.Id);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Contains(status.ToString(), problem.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.True(await db.Parcels.AnyAsync(p => p.Id == parcel.Id));
    }

    [Fact]
    public async Task Supervisor_CannotDelete_ReceivedParcelReferencedByLoadingPlan()
    {
        await using var db = CreateInMemoryDb();
        var truck = new Truck
        {
            Id = Guid.NewGuid(),
            TruckCode = "TRK-DEL-LP",
            RegistrationNumber = "REG-DEL-LP",
            TruckType = "Box Truck",
            Length = 4m,
            Width = 2m,
            Height = 2m,
            MaxWeightCapacity = 1000m,
            Status = TruckStatus.Available
        };
        var parcel = CreateParcel("PKG-DEL-LP-1", ParcelStatus.Received);
        var plan = new LoadingPlan
        {
            Id = Guid.NewGuid(),
            PlanCode = "LP-DEL-001",
            TruckId = truck.Id,
            Status = LoadingPlanStatus.Draft,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Trucks.Add(truck);
        db.Parcels.Add(parcel);
        db.LoadingPlans.Add(plan);
        db.LoadingPlanItems.Add(new LoadingPlanItem
        {
            Id = Guid.NewGuid(),
            LoadingPlanId = plan.Id,
            ParcelId = parcel.Id
        });
        await db.SaveChangesAsync();

        var controller = CreateController(
            db, CreatePrincipal(AppRole.OperationsStaff, OperationsDesignation.Supervisor));

        var result = await controller.Delete(parcel.Id);

        var conflict = Assert.IsType<ConflictObjectResult>(result);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        var problem = Assert.IsType<ProblemDetails>(conflict.Value);
        Assert.Contains("LP-DEL-001", problem.Detail);
        Assert.True(await db.Parcels.AnyAsync(p => p.Id == parcel.Id));
    }

    [Fact]
    public async Task Administrator_FollowsSameParcelDeletionEligibilityRules()
    {
        await using var db = CreateInMemoryDb();
        var eligible = CreateParcel("PKG-ADMIN-OK", ParcelStatus.Received);
        var delivered = CreateParcel("PKG-ADMIN-DEL", ParcelStatus.Delivered);
        db.Parcels.AddRange(eligible, delivered);
        await db.SaveChangesAsync();

        var controller = CreateController(db, CreatePrincipal(AppRole.Administrator));

        // Eligible Received parcel succeeds
        var okResult = await controller.Delete(eligible.Id);
        Assert.IsType<NoContentResult>(okResult);
        Assert.False(await db.Parcels.AnyAsync(p => p.Id == eligible.Id));

        // Delivered parcel is rejected with 409 even for Administrator
        var conflictResult = await controller.Delete(delivered.Id);
        var conflict = Assert.IsType<ConflictObjectResult>(conflictResult);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.StatusCode);
        Assert.True(await db.Parcels.AnyAsync(p => p.Id == delivered.Id));
    }

    [Fact]
    public async Task DeleteEndpoint_RequiresSupervisorOrAdminAndCsrf_AndRejectsOperator()
    {
        var method = typeof(ParcelsController).GetMethod(nameof(ParcelsController.Delete))!;
        var authAttr = method.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();
        Assert.Contains(authAttr, a => a.Policy == AuthPolicies.SupervisorOrAdmin);
        Assert.NotEmpty(method.GetCustomAttributes<ValidateCsrfAttribute>(inherit: true));

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(AuthPolicies.Configure);
        var auth = services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();

        var admin = CreatePrincipal(AppRole.Administrator);
        var supervisor = CreatePrincipal(AppRole.OperationsStaff, OperationsDesignation.Supervisor);
        var op = CreatePrincipal(AppRole.OperationsStaff, OperationsDesignation.Operator);
        var driver = CreatePrincipal(AppRole.Driver);

        Assert.True((await auth.AuthorizeAsync(admin, null, AuthPolicies.SupervisorOrAdmin)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(supervisor, null, AuthPolicies.SupervisorOrAdmin)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(op, null, AuthPolicies.SupervisorOrAdmin)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(driver, null, AuthPolicies.SupervisorOrAdmin)).Succeeded);
    }
}
