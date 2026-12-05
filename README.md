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
