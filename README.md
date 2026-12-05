# Comic Traffic

Comic Traffic is a full-stack application for discovering and comparing movies, TV series, comic books, books, and games using a unified cumulative rating consensus.

## Prerequisites

- **Frontend:** Node.js 20+ (`npm`)
- **Backend:** [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`dotnet --list-sdks`)

## Frontend Development

```bash
npm install
npm start       # Starts the Vite dev server at http://localhost:3000
npm test        # Runs the Vitest suite once
npm run build   # Builds the production site in build/
```

## Backend Development (.NET 10 API)

The backend API lives in `backend/ComicTraffic.Api`.

```bash
dotnet restore backend/ComicTraffic.sln
dotnet run --project backend/ComicTraffic.Api
```

- Listens on `http://localhost:5120` in `Development` mode (`swagger` UI at `http://localhost:5120/swagger`).
- Automatically falls back to an in-memory database when PostgreSQL is not configured locally (`Database:UseInMemoryWhenPostgresOffline = true` in `backend/ComicTraffic.Api/appsettings.json`).
- Run backend unit tests with:

```bash
dotnet test backend/ComicTraffic.sln
```
