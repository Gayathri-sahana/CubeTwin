using System.Net;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using CubeTwin.Api.Data;
using CubeTwin.Api.Hubs;
using CubeTwin.Api.Models.Auth;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);

// Controllers. Enums (like parcel status) are sent and read as text, e.g. "Received".
builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(allowIntegerValues: false));
    });

builder.Services.AddOpenApi();
builder.Services.AddSignalR();

// Database. The connection string comes from configuration (user secrets or the
// ConnectionStrings__DefaultConnection environment variable). It is never hardcoded.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") ?? "";
builder.Services.AddDbContext<CubeTwinDbContext>(options =>
    options.UseNpgsql(connectionString));

// Persistent Data Protection keys for auth cookies, antiforgery tokens, and invitation tokens.
builder.Services.AddCubeTwinDataProtection(builder.Configuration, builder.Environment);

// Stage 2A authentication foundation: Identity cookie auth, claims factory, custom SecurityStamp
// validation, CSRF/antiforgery, and named RBAC policies. Existing operational controllers remain
// unaffected until Stage 2C.
builder.Services
    .AddIdentityCore<ApplicationUser>(IdentitySecuritySettings.Apply)
    .AddRoles<ApplicationRole>()
    .AddUserValidator<EmailAsUserNameValidator>()
    .AddClaimsPrincipalFactory<CubeTwinClaimsPrincipalFactory>()
    .AddEntityFrameworkStores<CubeTwinDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddScoped<ISecurityStampValidator, CubeTwinSecurityStampValidator>();
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    options.ValidationInterval = IdentityAuthConfiguration.SecurityStampValidationInterval;
});
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
{
    options.TokenLifespan = IdentityAuthConfiguration.InvitationTokenLifespan;
});

builder.Services
    .AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddIdentityCookies();

builder.Services.ConfigureApplicationCookie(options =>
{
    IdentityAuthConfiguration.ConfigureApplicationCookie(options, builder.Environment);
});

builder.Services.AddAntiforgery(options =>
{
    IdentityAuthConfiguration.ConfigureAntiforgery(options, builder.Environment);
});

builder.Services.AddAuthorization(AuthPolicies.Configure);

builder.Services.AddScoped<LoginAccountRules>();
builder.Services.AddScoped<AdminBootstrapper>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IAdminUserService, AdminUserService>();

builder.Services.AddScoped<IAlertService, AlertService>();
builder.Services.AddScoped<IDriverService, DriverService>();
builder.Services.AddScoped<IDriverPortalService, DriverPortalService>();

// Conveyor Vision services (image storage provider: Local or AzureBlob, OpenCV, calibration, registration).
builder.Services.Configure<ConveyorVisionOptions>(
    builder.Configuration.GetSection(ConveyorVisionOptions.SectionName));
var storageProvider = builder.Configuration[$"{ConveyorVisionOptions.SectionName}:StorageProvider"]?.Trim();
if (string.Equals(storageProvider, "AzureBlob", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<IImageStorageService, AzureBlobParcelImageStorage>();
}
else
{
    builder.Services.AddSingleton<IImageStorageService, LocalImageStorageService>();
}
builder.Services.AddSingleton<IParcelImageStorage>(sp => sp.GetRequiredService<IImageStorageService>());
builder.Services.AddSingleton<IImageProcessingService, ImageProcessingService>();
builder.Services.AddSingleton<IOnnxInferenceService, OnnxInferenceService>();
builder.Services.AddSingleton<IScaleCalibrationService, ScaleCalibrationService>();
builder.Services.AddHttpClient<IPythonVisionClient, PythonVisionClient>();
builder.Services.AddSingleton<ILoadPackingService, ExtremePointPackingService>();
builder.Services.AddScoped<ILoadPlanService, LoadPlanService>();
builder.Services.AddScoped<IReportAnalyticsService, ReportAnalyticsService>();
builder.Services.AddScoped<IParcelDimensionService, ParcelDimensionService>();
builder.Services.AddScoped<IParcelDetectionService, ParcelDetectionService>();
builder.Services.AddScoped<IParcelRegistrationService, ParcelRegistrationService>();
builder.Services.Configure<ControlTowerOptions>(
    builder.Configuration.GetSection(ControlTowerOptions.SectionName));
builder.Services.Configure<ControlTowerLlmOptions>(
    builder.Configuration.GetSection(ControlTowerLlmOptions.SectionName));
builder.Services.AddSingleton<ControlTowerContextBuilder>();
builder.Services.AddSingleton<ControlTowerLlmValidator>();
builder.Services.AddSingleton<ControlTowerLlmCache>();
builder.Services.AddHttpClient<ILlmControlTowerProvider, GeminiControlTowerProvider>();
builder.Services.AddSingleton<IControlTowerExplanationService, ControlTowerExplanationService>();
builder.Services.AddSingleton<IControlTowerOperationalBriefService, ControlTowerOperationalBriefService>();
builder.Services.AddSingleton<IControlTowerNotificationService, ControlTowerNotificationService>();
builder.Services.AddScoped<IControlTowerAnalyzerService, ControlTowerAnalyzerService>();
builder.Services.AddScoped<DemoDataSeeder>();

// CORS. Add the production frontend URL(s) to Cors:AllowedOrigins in configuration.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:3000"];
if (allowedOrigins.Any(o => string.IsNullOrWhiteSpace(o) || o.Trim() == "*"))
{
    throw new InvalidOperationException(
        "Cors:AllowedOrigins must list explicit origins and cannot contain '*' when AllowCredentials() is enabled.");
}
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials());
});

// Reverse-proxy forwarded headers (e.g. Azure Container Apps Envoy TLS termination).
// Only trusts explicit KnownProxies or single-hop container ingress when configured.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;

    var configuredProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
    foreach (var proxyIp in configuredProxies)
    {
        if (IPAddress.TryParse(proxyIp, out var parsed))
        {
            options.KnownProxies.Add(parsed);
        }
    }

    var trustSingleHopContainerProxy = builder.Configuration.GetValue<bool>("ForwardedHeaders:TrustContainerAppsProxy");
    if (trustSingleHopContainerProxy)
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    }
});

var app = builder.Build();

// One-time first Administrator setup: `dotnet run -- --bootstrap-admin`.
// It never runs on a normal start and exposes no endpoint.
if (args.Contains(AdminBootstrapper.CommandLineFlag))
{
    return await AdminBootstrapper.RunFromCommandLineAsync(app.Services, app.Configuration);
}

// Explicit, idempotent demonstration dataset seeding: `dotnet run -- --seed-demo`.
// Never runs on a normal start and exposes no HTTP endpoint.
if (args.Contains(DemoDataSeeder.CommandLineFlag))
{
    return await DemoDataSeeder.RunFromCommandLineAsync(app.Services);
}

// Safe local-to-Azure Blob parcel image migration: `dotnet run -- --migrate-images [--dry-run] [--delete-verified-source]`.
if (args.Contains(ParcelImageMigrator.CommandLineFlag))
{
    return await ParcelImageMigrator.RunFromCommandLineAsync(app.Services, args);
}

// Return a generic error to clients. Details are only written to the server log.
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        var logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
        logger.LogError(exception, "Unhandled error while processing {Path}", context.Request.Path);

        var isForeignKeyViolation =
            exception is DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation } }
            || exception is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };

        if (isForeignKeyViolation)
        {
            context.Response.StatusCode = StatusCodes.Status409Conflict;
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Record is in use",
                Detail = "This record cannot be deleted because it is referenced by existing route or related records."
            });
            return;
        }

        var isDatabaseError = string.IsNullOrWhiteSpace(connectionString)
            || exception is DbUpdateException or System.Data.Common.DbException
            || exception?.InnerException is System.Data.Common.DbException;

        context.Response.StatusCode = isDatabaseError
            ? StatusCodes.Status503ServiceUnavailable
            : StatusCodes.Status500InternalServerError;

        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = context.Response.StatusCode,
            Title = isDatabaseError ? "Database unavailable" : "Unexpected server error",
            Detail = isDatabaseError
                ? "The database could not complete the request. Please try again later."
                : "Something went wrong. Please try again later."
        });
    });
});

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "CubeTwin API v1");
        options.RoutePrefix = "swagger";
    });
}
else
{
    app.UseHttpsRedirection();
}

app.UseCors("Frontend");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHub<ControlTowerHub>("/hubs/control-tower");

app.Run();
return 0;
