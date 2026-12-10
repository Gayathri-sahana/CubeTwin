# Stage 1: Restore & publish .NET 10 API
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY CubeTwin.Api/CubeTwin.Api.csproj CubeTwin.Api/
RUN dotnet restore CubeTwin.Api/CubeTwin.Api.csproj

COPY CubeTwin.Api/ CubeTwin.Api/
RUN dotnet publish CubeTwin.Api/CubeTwin.Api.csproj -c Release -o /app/publish --no-restore

# Stage 2: Production ASP.NET Core 10 runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

ENV ASPNETCORE_HTTP_PORTS=5113 \
    DOTNET_EnableDiagnostics=0

# Install curl for container HEALTHCHECK, libgomp1 for OpenCvSharp native Linux runtime, and prepare non-root directories
RUN apt-get update && apt-get install -y --no-install-recommends curl libgomp1 \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /var/lib/cubetwin/dp-keys /var/secrets/dataprotection /app/App_Data/conveyor-vision-images \
    && chown -R app:app /var/lib/cubetwin /var/secrets/dataprotection /app

COPY --from=build --chown=app:app /app/publish ./

USER app

EXPOSE 5113

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
    CMD ["sh", "-c", "curl -fsS http://127.0.0.1:5113/api/health/live || exit 1"]

ENTRYPOINT ["dotnet", "CubeTwin.Api.dll"]
