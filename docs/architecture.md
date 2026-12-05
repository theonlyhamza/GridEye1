# GridEye System Architecture

## 1. End-to-End Layered Data Flow
GridEye strictly separates the Python Computer Vision pipeline from the C# ASP.NET Core backend and Microsoft SQL Server database using a versioned HTTP/JSON REST contract (`schemaVersion: 1`).

```text
Phone Camera (DroidCam USB / Private LAN)
  └─> Python ML Service (ml-service/)
        ├─ camera.py            (OpenCV capture + exponential-backoff reconnect)
        ├─ detector.py          (Single-pass YOLO11n inference)
        ├─ tracker.py           (ByteTrack temporary IDs + TTL privacy pruning)
        ├─ object_detector.py   (backpack, handbag, suitcase thresholds)
        ├─ seat_association.py  (Lower-body overlap & bag IoU -> seatId)
        ├─ schemas.py           (Pydantic v2 Section 10 JSON payload)
        └─ sender.py / client   (O(1) bounded drop-oldest queue + X-Api-Key HTTP POST)
              │
              ▼  HTTP REST + JSON (X-Api-Key header)
C# ASP.NET Core Web API (src/GridEye.Api/)
  ├─ CorrelationIdMiddleware & ExceptionHandlingMiddleware
  ├─ RateLimiter ("ingestion" policy -> 429) & ApiKeyMiddleware (-> 401)
  ├─ FrameValidator (Schema, bounds, UTC freshness -> 400 / 404)
  ├─ OccupancyCoordinator (Thread-safe orchestration)
  ├─ GridEye.Core (Domain Models, DSA & State Machine)
  │     ├─ SeatManager          (Dictionary + maintained O(1) counters)
  │     ├─ OccupancyEngine      (Hysteresis state machine)
  │     ├─ SlidingWindowStats   (Queue + monotonic deque 5-min avg/max)
  │     ├─ AlertTriageQueue     (Binary heap PriorityQueue by severity & age)
  │     └─ UsageAnalytics       (Top-k min/max heaps for peak/quiet hours)
  ├─ OccupancyBackgroundService (Periodic snapshots & camera timeout sweeps)
  └─ GridEye.Infrastructure (EF Core DbContext, Repositories, UnitOfWork)
              │
              ▼  Entity Framework Core (SQL Server)
Microsoft SQL Server (GridEyeDb)
  ├─ Tables: StudyAreas, Cameras, Seats, OccupancyEvents, OccupancySnapshots, Alerts
  ├─ Trigger: TR_OccupancyEvents_PreventModify (INSTEAD OF UPDATE, DELETE -> THROW)
  └─ Views & Stored Procedures: vw_LiveSeatStatus, sp_GetPeakAndQuietHours, sp_GetDailyUsageTrend
              │
              ▼  JSON REST (/api/seats, /api/alerts, /api/history, /api/analytics, /api/health)
Web Dashboard (src/GridEye.Api/wwwroot/)
  └─ Pure HTML5 + Modular CSS + ES Modules + Chart.js
```

---

## 2. Seat State Machine (Hysteresis)
`OccupancyEngine` (`src/GridEye.Core/Algorithms/OccupancyEngine.cs`) eliminates single-frame flickering by requiring continuous confirming evidence before committing a transition:

```mermaid
stateDiagram-v2
    [*] --> Unknown
    Unknown --> Free: "No person & no bag >= 10s"
    Unknown --> Occupied: "Person overlap >= 5s"
    Free --> Occupied: "Person overlap >= 5s"
    Occupied --> Free: "No person & no bag >= 10s"
    Occupied --> ItemsLeftBehind: "Person gone & bag present >= configured threshold"
    ItemsLeftBehind --> Occupied: "Person returns >= 5s"
    ItemsLeftBehind --> Free: "Bag removed & empty >= 10s"
    Free --> Unknown: "Camera timeout or sustained low confidence"
    Occupied --> Unknown: "Camera timeout or sustained low confidence"
    ItemsLeftBehind --> Unknown: "Camera timeout or sustained low confidence"
```

---

## 3. Subject Mapping (DSA, CN, SE, ML)

| Course Subject | Applied Concepts & Concrete Code Artifacts |
|---|---|
| **DSA** | `Dictionary`/`HashSet` $O(1)$ lookup & maintained counters (`SeatManager`); Queue + monotonic decreasing `LinkedList` deque $O(1)$ amortized rolling max/avg (`SlidingWindowStats`); Binary heap `PriorityQueue` $O(\log n)$ triage (`AlertTriageQueue`); Top-$k$ min/max heaps $O(h \log k)$ (`UsageAnalytics`); Bounded $O(1)$ drop-oldest ring/deque (`BoundedDropOldestQueue`). |
| **Computer Networks (CN)** | Versioned HTTP/JSON REST contract, `X-Api-Key` header auth, correlation IDs (`X-Correlation-ID`), fixed-window rate limiting (`429`), status-specific retry rules (`429`/`5xx` exponential backoff, never `400`/`401`), RTT/payload byte measurement (`network_check.py`, `backend_client.py`), USB ADB tunnel / private LAN Packet Tracer topology. |
| **Software Engineering (SE)** | Clean N-tier architecture (`Core` / `Infrastructure` / `Api`), Repository & Unit of Work patterns, Dependency Injection, RFC 7807 `ProblemDetails`, append-only DB trigger, frontend separation of concerns, xUnit unit & `WebApplicationFactory` integration tests, `pytest`, SQL test suite, UML & SRS docs. |
| **Machine Learning (ML)** | Pretrained `yolo11n.pt` object detection + ByteTrack tracking, per-class confidence thresholds (`person`, `backpack`, `handbag`, `suitcase`), geometric lower-body seat association, baseline scenario logging (`baseline_test.py`), precision/recall/F1 evaluation (`evaluate_ml.py`). |
