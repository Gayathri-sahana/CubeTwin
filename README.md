# CubeTwin
AI-Driven 3D Volumetric Load Planner, Conveyor Vision and Smart Hub Digital Twin

CubeTwin is a software-only simulation. Parcels, conveyors and trucks are represented by simulated data, not hardware.

## Modules

- **Overview Dashboard** — Simulated operational snapshot of parcel flow, fleet capacity, and recent hub activity.
- **Parcel Management** — Simulated parcel intake, dimensions, weights, statuses, and truck assignments.
- **Truck Management** — Simulated fleet capacity, dimensions, weight limits, and loading utilization.
- **Conveyor Vision** *(planned)* — Simulated conveyor-side parcel scanning and inspection.
- **3D Load Planner** *(planned)* — Volumetric load planning and 3D visualization, responsible for:
  - 3D truck-loading visualization.
  - Visualizing parcel placement inside trucks.
  - Displaying the loading plan produced by the planner.
- **Fleet & Routes** — Simulated delivery routes, stops, dispatch lifecycle, and parcel stop assignments.
- **Alerts & Operations** — Operational alerts dashboard, alert lifecycle management, automatic triggers, and in-app notifications centre.
- **AI Control Tower** *(planned)* — AI-assisted operational insights and recommendations.
- **Reports & Analytics** *(planned)* — Operational performance reporting and analytics.

## Frontend

```powershell
cd frontend/cubetwin-web
npm install
npm run dev
```

Opens at http://localhost:3000.

## Backend (ASP.NET Core, .NET 10)

```powershell
cd backend
dotnet restore
dotnet run --project CubeTwin.Api --launch-profile http
```

- API: http://localhost:5113
- Swagger UI: http://localhost:5113/swagger
- Health: http://localhost:5113/api/health

The database is PostgreSQL (Supabase). Set the connection string with user secrets (it is never committed):

```powershell
cd backend/CubeTwin.Api
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<your Supabase connection string>"
cd ..
dotnet tool restore
dotnet dotnet-ef database update --project CubeTwin.Api
```

See [docs/API/Parcel-API.md](docs/API/Parcel-API.md) for the full API reference and setup details.

## Parcel Image Storage (Conveyor Vision)

Conveyor Vision parcel images are abstracted behind `IParcelImageStorage` / `IImageStorageService`:

- **`Local` (default for local development):** Stores images on the local filesystem under `ConveyorVision:StoragePath` (default `App_Data/conveyor-vision-images`).
- **`AzureBlob` (production / Azure Container Apps):** Stores images in a **private** Azure Blob Storage container (`PublicAccessType.None`) using streaming uploads/downloads. Public blob URLs and SAS tokens are never exposed; clients always fetch images through the authenticated `GET /api/conveyor-vision/parcels/{id}/image` endpoint.

### Configuration (`ConveyorVision` section)

| Key | Description | Default |
|---|---|---|
| `ConveyorVision:StorageProvider` | `"Local"` or `"AzureBlob"` | `"Local"` |
| `ConveyorVision:StoragePath` | Local filesystem root when `StorageProvider` is `"Local"` | `"App_Data/conveyor-vision-images"` |
| `ConveyorVision:AzureBlobServiceUri` | Blob service URI, e.g. `https://<account>.blob.core.windows.net` (required for `AzureBlob` unless using dev connection string) | `""` |
| `ConveyorVision:AzureBlobContainerName` | Private blob container name | `"parcel-images"` |
| `ConveyorVision:AzureManagedIdentityClientId` | Optional user-assigned Managed Identity client ID (`DefaultAzureCredential` uses system-assigned if omitted) | `""` |
| `ConveyorVision:AzureBlobConnectionString` | Local/Azurite development connection string only (never commit or use in production) | `""` |

### Azure Managed Identity Setup

1. Enable a System-Assigned or User-Assigned Managed Identity on the Backend Azure Container App.
2. Grant that identity the **`Storage Blob Data Contributor`** RBAC role on the target Azure Storage Account (or container scope).
3. Ensure public anonymous access is disabled on the Storage Account and container (`PublicAccessType.None`).
4. Configure environment variables on the Container App:
   - `ConveyorVision__StorageProvider=AzureBlob`
   - `ConveyorVision__AzureBlobServiceUri=https://<account>.blob.core.windows.net`
   - `ConveyorVision__AzureBlobContainerName=parcel-images`
   - `ConveyorVision__AzureManagedIdentityClientId=<client-id>` (only if using a user-assigned identity)

### Migrating Existing Local Images to Azure Blob Storage

Existing files in `App_Data/conveyor-vision-images` use the same `{Guid:N}{ext}` `ImageReference` as blob names, so database records remain unchanged. Run the built-in migration CLI (`ParcelImageMigrator`) from `backend/CubeTwin.Api`:

```bash
# 1. Dry run (no uploads or deletions)
dotnet run -- --migrate-images --dry-run

# 2. Upload missing blobs and verify existence + byte length (preserves local files)
dotnet run -- --migrate-images

# 3. Optional: delete local source files ONLY after remote blob size/existence is verified
dotnet run -- --migrate-images --delete-verified-source
```

### Testing Storage Providers

Run the backend test suite (includes `LocalImageStorageService`, mocked `AzureBlobParcelImageStorage`, `ParcelImageMigrator`, and controller authorization tests without requiring Azure credentials):

```bash
cd backend
dotnet test CubeTwin.Api.Tests/CubeTwin.Api.Tests.csproj
```
