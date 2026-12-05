# GridEye Setup & Run Guide

## Prerequisites
- **SQL Server:** Microsoft SQL Server (local `localhost` instance) + SSMS or `sqlcmd`
- **.NET SDK:** .NET 10 SDK (`dotnet --version`)
- **Python:** Python 3.11+ with `pip`
- **Phone Camera (optional for live feed):** DroidCam installed on Android + DroidCam Client / USB ADB

---

## 1. Database Setup (`database/`)
Execute scripts in order in SSMS or via `sqlcmd` from the repository root:

```powershell
sqlcmd -S localhost -E -C -i database\01_schema.sql
sqlcmd -S localhost -E -C -i database\02_seed.sql
sqlcmd -S localhost -E -C -i database\03_tests.sql
# Optional multi-day telemetry for dashboard charts:
sqlcmd -S localhost -E -C -i database\04_demo_data.sql
```

Expected verification output from `03_tests.sql`: `15 PASSED, 0 FAILED.`

---

## 2. Backend API (`src/GridEye.Api/`)
1. Configure local API key outside Git using `appsettings.Development.json` (gitignored; see `src/GridEye.Api/appsettings.Development.example.json`) or environment variable `GRIDEYE_API_KEY`.
2. Run unit and integration tests:
   ```powershell
   dotnet test GridEye.slnx
   ```
3. Start the ASP.NET Core Web API:
   ```powershell
   dotnet run --project src\GridEye.Api\GridEye.Api.csproj
   ```
4. Verify endpoints in your browser:
   - Dashboard: `http://localhost:5110/`
   - Swagger UI: `http://localhost:5110/swagger`
   - Health Check: `http://localhost:5110/api/health`

---

## 3. Python ML Service (`ml-service/`)
1. Create `.env` from template (never commit `.env`):
   ```powershell
   cd ml-service
   Copy-Item .env.example .env
   ```
   Edit `.env` to set `GRIDEYE_CAMERA_SOURCE` (e.g., `0` or `1`) and `GRIDEYE_API_KEY` matching your backend `Security:IngestionApiKey`.
2. Install dependencies and run unit tests:
   ```powershell
   pip install -r requirements.txt
   python -m pytest -v
   ```
3. Find your camera index:
   ```powershell
   python tools\list_cameras.py
   ```
4. Calibrate seat rectangles (drag boxes, `S` to save, `--push` to sync to API):
   ```powershell
   python tools\calibrate_seats.py --push
   ```
5. Check network & API key connectivity:
   ```powershell
   python tools\network_check.py --test-ingest
   ```
6. Start live detection & backend streaming:
   ```powershell
   python main.py
   ```
