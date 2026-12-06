using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using CubeTwin.Api.Data;
using CubeTwin.Api.Hubs;
using CubeTwin.Api.Services;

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
builder.Services.AddScoped<IAlertService, AlertService>();
builder.Services.AddScoped<IDriverService, DriverService>();

// Conveyor Vision services (image storage, OpenCV processing, ONNX inference, calibration, registration).
builder.Services.Configure<ConveyorVisionOptions>(
    builder.Configuration.GetSection(ConveyorVisionOptions.SectionName));
builder.Services.AddSingleton<IImageStorageService, LocalImageStorageService>();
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

// CORS. Add the production frontend URL to Cors:AllowedOrigins in configuration later.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:3000"];
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials());
});

var app = builder.Build();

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
app.UseAuthorization();
app.MapControllers();
app.MapHub<ControlTowerHub>("/hubs/control-tower");

app.Run();
