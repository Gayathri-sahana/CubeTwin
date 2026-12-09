using System.Net;
using System.Text;
using CubeTwin.Api.Controllers;
using CubeTwin.Api.Data;
using CubeTwin.Api.Services;
using CubeTwin.Api.Services.Auth;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CubeTwin.Api.Tests;

public class ProductionSecurityHardeningTests
{
    private sealed class FakeHostEnvironment(string environmentName, string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "CubeTwin.Api";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class CapturingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? CapturedApiKeyHeader { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            CapturedApiKeyHeader = request.Headers.TryGetValues("X-Vision-Api-Key", out var vals)
                ? vals.FirstOrDefault()
                : null;
            return Task.FromResult(responder(request));
        }
    }

    [Fact]
    public async Task PythonVisionClient_SendsApiKeyHeaderOnlyWhenConfigured()
    {
        const string okPayload = """{"modelAvailable":true,"modelUsed":"test","statusMessage":"ok","warnings":[],"imageWidthPx":100,"imageHeightPx":100}""";

        var handlerWithKey = new CapturingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(okPayload, Encoding.UTF8, "application/json")
        });
        var clientWithKey = new PythonVisionClient(
            new HttpClient(handlerWithKey),
            Options.Create(new ConveyorVisionOptions
            {
                InferenceServiceUrl = "http://vision.internal:8001",
                InferenceApiKey = "secret-key-123"
            }),
            NullLogger<PythonVisionClient>.Instance);

        var res1 = await clientWithKey.EstimateAsync([1, 2, 3], "box.png", null);
        Assert.NotNull(res1);
        Assert.Equal("secret-key-123", handlerWithKey.CapturedApiKeyHeader);

        var handlerNoKey = new CapturingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(okPayload, Encoding.UTF8, "application/json")
        });
        var clientNoKey = new PythonVisionClient(
            new HttpClient(handlerNoKey),
            Options.Create(new ConveyorVisionOptions
            {
                InferenceServiceUrl = "http://127.0.0.1:8001",
                InferenceApiKey = null
            }),
            NullLogger<PythonVisionClient>.Instance);

        var res2 = await clientNoKey.EstimateAsync([1, 2, 3], "box.png", null);
        Assert.NotNull(res2);
        Assert.Null(handlerNoKey.CapturedApiKeyHeader);
    }

    [Fact]
    public async Task HealthController_LiveAndReady_DoNotLeakSecrets()
    {
        var dbOpts = new DbContextOptionsBuilder<CubeTwinDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new CubeTwinDbContext(dbOpts);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = ""
            })
            .Build();

        var controller = new HealthController(db, config);

        var live = Assert.IsType<OkObjectResult>(controller.Live());
        Assert.Equal(StatusCodes.Status200OK, live.StatusCode);

        var ready = Assert.IsType<ObjectResult>(await controller.Ready(CancellationToken.None));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, ready.StatusCode);
    }

    [Fact]
    public async Task CorrelationIdMiddleware_PropagatesSafeId_AndReplacesUnsafeInput()
    {
        var middleware = new CorrelationIdMiddleware(
            _ => Task.CompletedTask,
            NullLogger<CorrelationIdMiddleware>.Instance);

        var ctx1 = new DefaultHttpContext();
        ctx1.Request.Headers[CorrelationIdMiddleware.HeaderName] = "req-123_abc";
        await middleware.InvokeAsync(ctx1);
        Assert.Equal("req-123_abc", ctx1.TraceIdentifier);

        var ctx2 = new DefaultHttpContext();
        ctx2.Request.Headers[CorrelationIdMiddleware.HeaderName] = "bad\r\ninjection";
        await middleware.InvokeAsync(ctx2);
        Assert.NotEqual("bad\r\ninjection", ctx2.TraceIdentifier);
        Assert.Equal(32, ctx2.TraceIdentifier.Length);
    }

    [Fact]
    public void IdentityAuthConfiguration_EnforcesHostCookiesInProduction()
    {
        var prodEnv = new FakeHostEnvironment(Environments.Production, "/app");
        var cookieOpts = new CookieAuthenticationOptions();
        IdentityAuthConfiguration.ConfigureApplicationCookie(cookieOpts, prodEnv);

        Assert.Equal("__Host-cubetwin.auth", cookieOpts.Cookie.Name);
        Assert.Equal("/", cookieOpts.Cookie.Path);
        Assert.Null(cookieOpts.Cookie.Domain);
        Assert.True(cookieOpts.Cookie.HttpOnly);
        Assert.Equal(SameSiteMode.Lax, cookieOpts.Cookie.SameSite);
        Assert.Equal(CookieSecurePolicy.Always, cookieOpts.Cookie.SecurePolicy);
        Assert.True(cookieOpts.SlidingExpiration);

        var afOpts = new AntiforgeryOptions();
        IdentityAuthConfiguration.ConfigureAntiforgery(afOpts, prodEnv);
        Assert.Equal("__Host-cubetwin.antiforgery", afOpts.Cookie.Name);
        Assert.Equal("X-CSRF-TOKEN", afOpts.HeaderName);
        Assert.Equal(CookieSecurePolicy.Always, afOpts.Cookie.SecurePolicy);
    }

    [Fact]
    public void DataProtectionConfiguration_RejectsUnsafeProductionKeyDirectories()
    {
        var prodEnv = new FakeHostEnvironment(Environments.Production, "/app");
        var emptyConfig = new ConfigurationBuilder().Build();
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.ResolveKeyDirectory(emptyConfig, prodEnv));

        var tempConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [DataProtectionConfiguration.KeyDirectoryConfigKey] = Path.GetTempPath()
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() =>
            DataProtectionConfiguration.ResolveKeyDirectory(tempConfig, prodEnv));
    }
}
