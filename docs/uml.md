# GridEye UML Diagrams

## 1. Use Case Diagram

```mermaid
flowchart LR
    Student["Student"]
    Staff["Library Staff"]
    Admin["System Admin"]

    subgraph GridEyeSystem["GridEye Seat Monitoring System"]
        UC1["View Live Seat Availability & Counts"]
        UC2["View Peak & Quiet Study Hours Charts"]
        UC3["Inspect Seat Audit Trail"]
        UC4["Review Prioritized Unattended-Item Alerts"]
        UC5["Verify or Dismiss Alerts with Notes"]
        UC6["Calibrate Seat Bounding Rectangles"]
        UC7["Check API, Camera & SQL Health"]
        UC8["Run ML Baseline & Evaluation Benchmarks"]
    end

    Student --> UC1
    Student --> UC2

    Staff --> UC1
    Staff --> UC2
    Staff --> UC3
    Staff --> UC4
    Staff --> UC5

    Admin --> UC6
    Admin --> UC7
    Admin --> UC8
```

---

## 2. Sequence Diagram (Frame Ingestion, State Transition, Alert & Staff Verification)

```mermaid
sequenceDiagram
    autonumber
    participant Cam as "DroidCam / CameraStream"
    participant ML as "Python ML (YoloDetector + SeatAssociation)"
    participant Queue as "AsyncFrameSender (Drop-Oldest Queue)"
    participant API as "GridEye.Api (Middleware + FrameValidator)"
    participant Engine as "OccupancyEngine + AlertTriageQueue"
    participant DB as "SQL Server (GridEyeDb)"
    participant UI as "Dashboard (wwwroot/js/app.js)"

    Cam->>ML: "read_frame()"
    ML->>ML: "track_frame() + associate_detections()"
    ML->>Queue: "submit(FramePayload v1)"
    Queue->>API: "POST /api/camera/ingest (X-Api-Key)"
    API->>API: "RateLimiter + ApiKeyMiddleware + FrameValidator"
    API->>Engine: "ProcessObservation(observation)"
    Engine-->>API: "Transitions + PossibleUnattendedItem Alert"
    API->>DB: "Update Seats, Append OccupancyEvents, Insert Alert"
    API-->>Queue: "200 OK (counts, transitionsCommitted, alertsRaised)"

    loop "Every 1.5s"
        UI->>API: "GET /api/seats & GET /api/alerts"
        API-->>UI: "Seat states + priority-ordered alerts"
    end

    UI->>API: "POST /api/alerts/{id}/verify (staffId, notes)"
    API->>DB: "Update Alert Status = Verified"
    API-->>UI: "200 OK (Updated Alert)"
```

---

## 3. Class Diagram (`GridEye.Core` Domain, DSA & Interfaces)

```mermaid
classDiagram
    class SeatStatus {
        <<enumeration>>
        Free
        Occupied
        ItemsLeftBehind
        Unknown
    }

    class AlertSeverity {
        <<enumeration>>
        Low = 1
        Medium = 2
        High = 3
        Critical = 4
    }

    class Seat {
        +string SeatId
        +int StudyAreaId
        +string CameraId
        +int RectX
        +int RectY
        +int RectWidth
        +int RectHeight
        +SeatStatus CurrentStatus
        +GetBoundsOrDefault() BoundingBox
    }

    class OccupancyEvent {
        +long EventId
        +string SeatId
        +string CameraId
        +SeatStatus PreviousStatus
        +SeatStatus NewStatus
        +double Confidence
        +DateTimeOffset RecordedAtUtc
    }

    class Alert {
        +long AlertId
        +string SeatId
        +string CameraId
        +AlertSeverity Severity
        +byte SeverityScore
        +AlertStatus Status
        +string DetectedItemClass
        +string VerifiedBy
    }

    class SeatManager {
        -Dictionary~string,Seat~ _seats
        -HashSet~string~ _seatIds
        +AddSeat(Seat) bool
        +TryGetSeat(string, out Seat) bool
        +UpdateStatus(string, SeatStatus) bool
        +CountByStatus(SeatStatus) int
        +GetCounts() SeatCounts
    }

    class OccupancyEngine {
        -SeatManager _seatManager
        -OccupancyEngineOptions _options
        +ProcessObservation(FrameObservation) OccupancyEvaluationResult
        +EvaluateCameraTimeouts(DateTimeOffset) OccupancyEvaluationResult
    }

    class SlidingWindowStats {
        -Queue _window
        -LinkedList _maxDeque
        +Record(DateTimeOffset, int) void
        +CurrentAverage double
        +CurrentMax int
    }

    class AlertTriageQueue {
        -PriorityQueue _heap
        +TryEnqueue(Alert) bool
        +Dequeue() Alert
        +TryPeek(out Alert) bool
    }

    class UsageAnalytics {
        +AggregateSnapshotsByHour(IEnumerable~OccupancySnapshot~) IReadOnlyList
        +GetPeakHours(IEnumerable, int) IReadOnlyList
        +GetQuietHours(IEnumerable, int) IReadOnlyList
    }

    class IUnitOfWork {
        <<interface>>
        +ISeatRepository Seats
        +IOccupancyEventRepository OccupancyEvents
        +IOccupancySnapshotRepository OccupancySnapshots
        +IAlertRepository Alerts
        +SaveChangesAsync() Task~int~
    }

    OccupancyEngine --> SeatManager
    OccupancyEngine ..> OccupancyEvent : creates
    OccupancyEngine ..> Alert : creates
    SeatManager "1" o-- "*" Seat
    AlertTriageQueue "*" o-- "*" Alert
    Seat --> SeatStatus
    Alert --> AlertSeverity
```

---

## 4. Deployment Diagram

```mermaid
flowchart LR
    subgraph Phone["Android Phone"]
        DroidCam["DroidCam App (640x480 Video)"]
    end

    subgraph Transport["Private Transport (USB / LAN)"]
        ADB["USB ADB Tunnel (127.0.0.1:4747) or Private Wi-Fi"]
    end

    subgraph Laptop["Windows Laptop / Host Server"]
        Python["Python 3.11+ ML Service (YOLO11n + OpenCV)"]
        Kestrel["ASP.NET Core Web API (Kestrel :5110)"]
        SQL["Microsoft SQL Server (localhost / GridEyeDb)"]
        Browser["Staff / Student Browser (http://localhost:5110/)"]
    end

    DroidCam --> ADB
    ADB --> Python
    Python -->|"HTTP REST + JSON (X-Api-Key)"| Kestrel
    Kestrel -->|"EF Core / TDS (:1433)"| SQL
    Browser -->|"HTTP GET/POST + Chart.js"| Kestrel
```
