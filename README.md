# CubeTwin
AI-Driven 3D Volumetric Load Planner, Conveyor Vision and Smart Hub Digital Twin

CubeTwin is a software-only simulation. Parcels, conveyors and trucks are represented by simulated data, not hardware.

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
