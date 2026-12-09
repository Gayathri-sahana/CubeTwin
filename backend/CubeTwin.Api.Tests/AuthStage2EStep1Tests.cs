using System.Reflection;
using System.Security.Claims;
using CubeTwin.Api.Hubs;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CubeTwin.Api.Tests;

public class AuthStage2EStep1Tests
{
    private sealed class TestHubCallerContext : HubCallerContext
    {
        private readonly CancellationTokenSource _abortCts = new();
        private readonly Dictionary<object, object?> _items = new();

        public TestHubCallerContext(string connectionId, ClaimsPrincipal? user)
        {
            ConnectionId = connectionId;
            User = user;
        }

        public bool WasAborted { get; private set; }

        public override string ConnectionId { get; }
        public override string? UserIdentifier => User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        public override ClaimsPrincipal? User { get; }
        public override IDictionary<object, object?> Items => _items;
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => _abortCts.Token;

        public override void Abort()
        {
            WasAborted = true;
            _abortCts.Cancel();
        }
    }

    private sealed class RecordingGroupManager : IGroupManager
    {
        public List<(string ConnectionId, string GroupName)> Added { get; } = [];
        public List<(string ConnectionId, string GroupName)> Removed { get; } = [];

        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Added.Add((connectionId, groupName));
            return Task.CompletedTask;
        }

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
        {
            Removed.Add((connectionId, groupName));
            return Task.CompletedTask;
        }
    }

    private sealed class GroupOnlyHubContext : IHubContext<ControlTowerHub>
    {
        public GroupOnlyHubClients HubClients { get; } = new();
        public IHubClients Clients => HubClients;
        public IGroupManager Groups => throw new NotImplementedException();
    }

    private sealed class GroupOnlyHubClients : IHubClients
    {
        public List<(string GroupName, string Method, object?[] Args)> GroupCalls { get; } = [];

        public IClientProxy All =>
            throw new InvalidOperationException("ControlTowerNotificationService must not broadcast via Clients.All.");

        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) =>
            throw new InvalidOperationException("Unexpected AllExcept call.");

        public IClientProxy Client(string connectionId) =>
            throw new InvalidOperationException("Unexpected Client call.");

        public IClientProxy Clients(IReadOnlyList<string> connectionIds) =>
            throw new InvalidOperationException("Unexpected Clients call.");

        public IClientProxy Group(string groupName) =>
            new RecordingGroupProxy(groupName, GroupCalls);

        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) =>
            throw new InvalidOperationException("Unexpected GroupExcept call.");

        public IClientProxy Groups(IReadOnlyList<string> groupNames) =>
            throw new InvalidOperationException("Unexpected Groups call.");

        public IClientProxy User(string userId) =>
            throw new InvalidOperationException("Unexpected User call.");

        public IClientProxy Users(IReadOnlyList<string> userIds) =>
            throw new InvalidOperationException("Unexpected Users call.");
    }

    private sealed class RecordingGroupProxy(
        string groupName,
        List<(string GroupName, string Method, object?[] Args)> calls) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            calls.Add((groupName, method, args));
            return Task.CompletedTask;
        }
    }

    private static ClaimsPrincipal CreatePrincipal(
        bool authenticated = true,
        string? userId = null,
        string[]? roles = null,
        string? designation = null,
        string? driverId = null)
    {
        var claims = new List<Claim>();
        if (userId is not null)
            claims.Add(new Claim(ClaimTypes.NameIdentifier, userId));
        if (roles is not null)
        {
            foreach (var role in roles)
                claims.Add(new Claim(ClaimTypes.Role, role));
        }
        if (designation is not null)
            claims.Add(new Claim(CubeTwinClaimTypes.Designation, designation));
        if (driverId is not null)
            claims.Add(new Claim(CubeTwinClaimTypes.DriverId, driverId));

        var identity = authenticated
            ? new ClaimsIdentity(claims, "Identity.Application")
            : new ClaimsIdentity(claims);
        return new ClaimsPrincipal(identity);
    }

    private static IAuthorizationService BuildAuthorizationService()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(AuthPolicies.Configure);
        return services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();
    }

    [Fact]
    public void ControlTowerHub_RequiresControlTowerAccessPolicy_AndDoesNotAllowAnonymous()
    {
        var hubType = typeof(ControlTowerHub);
        var authorizeAttributes = hubType.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToList();
        Assert.Contains(authorizeAttributes, a => a.Policy == AuthPolicies.ControlTowerAccess);

        var allowAnonymous = hubType.GetCustomAttributes<AllowAnonymousAttribute>(inherit: true).ToList();
        Assert.Empty(allowAnonymous);
    }

    [Fact]
    public async Task ControlTowerAccessPolicy_AllowsAdminSupervisorOperator_AndRejectsAnonymousAndDriver()
    {
        var auth = BuildAuthorizationService();

        var anonymous = CreatePrincipal(authenticated: false);
        var driver = CreatePrincipal(
            userId: Guid.NewGuid().ToString(),
            roles: [nameof(AppRole.Driver)],
            driverId: Guid.NewGuid().ToString());
        var admin = CreatePrincipal(
            userId: Guid.NewGuid().ToString(),
            roles: [nameof(AppRole.Administrator)]);
        var supervisor = CreatePrincipal(
            userId: Guid.NewGuid().ToString(),
            roles: [nameof(AppRole.OperationsStaff)],
            designation: nameof(OperationsDesignation.Supervisor));
        var op = CreatePrincipal(
            userId: Guid.NewGuid().ToString(),
            roles: [nameof(AppRole.OperationsStaff)],
            designation: nameof(OperationsDesignation.Operator));

        Assert.False((await auth.AuthorizeAsync(anonymous, null, AuthPolicies.ControlTowerAccess)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(driver, null, AuthPolicies.ControlTowerAccess)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(admin, null, AuthPolicies.ControlTowerAccess)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(supervisor, null, AuthPolicies.ControlTowerAccess)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(op, null, AuthPolicies.ControlTowerAccess)).Succeeded);
    }

    [Fact]
    public async Task OnConnectedAsync_AssignsServerControlledGroups_ForAdminSupervisorAndOperator()
    {
        // Administrator -> operations-all + admins (not supervisors)
        var adminCtx = new TestHubCallerContext(
            "conn-admin",
            CreatePrincipal(userId: Guid.NewGuid().ToString(), roles: [nameof(AppRole.Administrator)]));
        var adminGroups = new RecordingGroupManager();
        var adminHub = new ControlTowerHub { Context = adminCtx, Groups = adminGroups };
        await adminHub.OnConnectedAsync();

        Assert.False(adminCtx.WasAborted);
        Assert.Equal(
            [ControlTowerHub.OperationsAllGroup, ControlTowerHub.AdminsGroup],
            adminGroups.Added.Select(x => x.GroupName).ToArray());
        Assert.DoesNotContain(adminGroups.Added, x => x.GroupName == ControlTowerHub.SupervisorsGroup);

        // Supervisor -> operations-all + supervisors (not admins)
        var supCtx = new TestHubCallerContext(
            "conn-sup",
            CreatePrincipal(
                userId: Guid.NewGuid().ToString(),
                roles: [nameof(AppRole.OperationsStaff)],
                designation: nameof(OperationsDesignation.Supervisor)));
        var supGroups = new RecordingGroupManager();
        var supHub = new ControlTowerHub { Context = supCtx, Groups = supGroups };
        await supHub.OnConnectedAsync();

        Assert.False(supCtx.WasAborted);
        Assert.Equal(
            [ControlTowerHub.OperationsAllGroup, ControlTowerHub.SupervisorsGroup],
            supGroups.Added.Select(x => x.GroupName).ToArray());
        Assert.DoesNotContain(supGroups.Added, x => x.GroupName == ControlTowerHub.AdminsGroup);

        // Operator -> operations-all ONLY (never supervisors or admins)
        var opCtx = new TestHubCallerContext(
            "conn-op",
            CreatePrincipal(
                userId: Guid.NewGuid().ToString(),
                roles: [nameof(AppRole.OperationsStaff)],
                designation: nameof(OperationsDesignation.Operator)));
        var opGroups = new RecordingGroupManager();
        var opHub = new ControlTowerHub { Context = opCtx, Groups = opGroups };
        await opHub.OnConnectedAsync();

        Assert.False(opCtx.WasAborted);
        Assert.Equal(
            [ControlTowerHub.OperationsAllGroup],
            opGroups.Added.Select(x => x.GroupName).ToArray());
        Assert.DoesNotContain(opGroups.Added, x => x.GroupName == ControlTowerHub.SupervisorsGroup);
        Assert.DoesNotContain(opGroups.Added, x => x.GroupName == ControlTowerHub.AdminsGroup);
    }

    public static IEnumerable<object[]> InvalidPrincipals()
    {
        var uid = Guid.NewGuid().ToString();
        var drv = Guid.NewGuid().ToString();

        yield return ["anonymous", CreatePrincipal(authenticated: false)];
        yield return ["missing-userid", CreatePrincipal(userId: null, roles: [nameof(AppRole.Administrator)])];
        yield return ["non-guid-userid", CreatePrincipal(userId: "not-a-guid", roles: [nameof(AppRole.Administrator)])];
        yield return ["driver-role", CreatePrincipal(userId: uid, roles: [nameof(AppRole.Driver)], driverId: drv)];
        yield return ["dual-admin-and-ops", CreatePrincipal(userId: uid, roles: [nameof(AppRole.Administrator), nameof(AppRole.OperationsStaff)], designation: nameof(OperationsDesignation.Supervisor))];
        yield return ["admin-with-designation", CreatePrincipal(userId: uid, roles: [nameof(AppRole.Administrator)], designation: nameof(OperationsDesignation.Supervisor))];
        yield return ["admin-with-driverid", CreatePrincipal(userId: uid, roles: [nameof(AppRole.Administrator)], driverId: drv)];
        yield return ["ops-missing-designation", CreatePrincipal(userId: uid, roles: [nameof(AppRole.OperationsStaff)], designation: null)];
        yield return ["ops-invalid-designation", CreatePrincipal(userId: uid, roles: [nameof(AppRole.OperationsStaff)], designation: "Dispatcher")];
        yield return ["ops-numeric-designation", CreatePrincipal(userId: uid, roles: [nameof(AppRole.OperationsStaff)], designation: "99")];
        yield return ["ops-with-driverid", CreatePrincipal(userId: uid, roles: [nameof(AppRole.OperationsStaff)], designation: nameof(OperationsDesignation.Operator), driverId: drv)];
    }

    [Theory]
    [MemberData(nameof(InvalidPrincipals))]
    public async Task OnConnectedAsync_AbortsAndAddsNoGroups_ForInvalidClaimCombinations(
        string scenario,
        ClaimsPrincipal principal)
    {
        var ctx = new TestHubCallerContext($"conn-{scenario}", principal);
        var groups = new RecordingGroupManager();
        var hub = new ControlTowerHub { Context = ctx, Groups = groups };

        await hub.OnConnectedAsync();

        Assert.True(ctx.WasAborted, $"Expected scenario '{scenario}' to abort connection.");
        Assert.Empty(groups.Added);
    }

    [Fact]
    public async Task NotificationService_TargetsOperationsAllGroup_NeverClientsAll()
    {
        var hubContext = new GroupOnlyHubContext();
        var service = new ControlTowerNotificationService(
            hubContext,
            NullLogger<ControlTowerNotificationService>.Instance);

        var entityId = Guid.NewGuid();
        var evt = new ControlTowerUpdateEvent(
            "ParcelCreated",
            "Parcel",
            entityId,
            "Parcel PKG-100 registered.",
            DateTime.UtcNow);

        await service.PublishAsync(evt);

        var call = Assert.Single(hubContext.HubClients.GroupCalls);
        Assert.Equal(ControlTowerHub.OperationsAllGroup, call.GroupName);
        Assert.Equal(ControlTowerNotificationService.EventName, call.Method);
        var payload = Assert.IsType<ControlTowerUpdateEvent>(call.Args[0]);
        Assert.Equal(evt, payload);
    }

    [Fact]
    public void ControlTowerHub_ExposesNoClientCallableOperationalOrGroupMethods()
    {
        var allowedLifecycleOverrides = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(Hub.OnConnectedAsync),
            nameof(Hub.OnDisconnectedAsync)
        };

        var declaredPublicInstanceMethods = typeof(ControlTowerHub)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName && !allowedLifecycleOverrides.Contains(m.Name))
            .Select(m => m.Name)
            .ToList();

        Assert.Empty(declaredPublicInstanceMethods);
    }
}
