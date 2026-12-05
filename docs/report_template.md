# GridEye Final Semester Project Report (Template)

> **Integrity Rule (Section 4 & 15):** Replace `[MEASURED_VALUE]` placeholders strictly with outputs recorded from `tools/baseline_test.py`, `tools/evaluate_ml.py`, and `tools/network_check.py`. Never invent unmeasured accuracy numbers.

---

## 1. Executive Summary
GridEye is a camera-based library seat monitoring system combining Computer Vision (Python + YOLO11n), an ASP.NET Core REST API, Data Structures & Algorithms (O(1) seat counters, hysteresis state machine, sliding-window monotonic deque, priority heap, top-$k$ heaps), Computer Networks (HTTP/JSON REST, rate limiting, USB ADB / private LAN topology), and Microsoft SQL Server (append-only audit triggers and analytics).

---

## 2. Team Contribution Breakdown
| Team Member | Role & Ownership | Key Deliverables |
|---|---|---|
| **Member 1** | ML & Computer Vision | `ml-service/app/*`, `tools/list_cameras.py`, `calibrate_seats.py`, `baseline_test.py`, `evaluate_ml.py` |
| **Member 2** | Backend & DSA | `src/GridEye.Core/*` (`SeatManager`, `OccupancyEngine`, `SlidingWindowStats`, `AlertTriageQueue`, `UsageAnalytics`), `src/GridEye.Api/*` |
| **Member 3** | Database & Computer Networks | `database/01_schema.sql`–`06_useful_queries.sql`, `GridEye.Infrastructure`, `network_check.py`, `docs/network_topology.md` |
| **Member 4** | Frontend & Software Engineering | `src/GridEye.Api/wwwroot/*` (CSS, ES modules, Chart.js), `docs/requirements.md`, `architecture.md`, `uml.md`, `test_plan.md` |

---

## 3. DSA Complexity Analysis
| Data Structure / Algorithm | Implementation File | Time Complexity | Purpose in GridEye |
|---|---|---|---|
| `Dictionary<string, Seat>` + `HashSet<string>` + counters | `SeatManager.cs` | $O(1)$ average lookup, $O(1)$ count read | Instant seat state lookup and live dashboard counts |
| `Queue` + monotonic decreasing `LinkedList` deque | `SlidingWindowStats.cs` | $O(1)$ amortized per sample | 5-minute rolling average and peak occupancy |
| Binary Heap (`PriorityQueue`) | `AlertTriageQueue.cs` | $O(\log n)$ enqueue/dequeue, $O(1)$ peek | Triage unattended-item alerts by severity then oldest timestamp |
| Bounded Min/Max Heaps (`PriorityQueue`) | `UsageAnalytics.cs` | $O(h \log k)$ over $h$ hours | Top-$k$ peak hours and quietest study hours |
| Bounded Drop-Oldest `deque` | `sender.py` (`BoundedDropOldestQueue`) | $O(1)$ enqueue/evict | Prevents stale frame backlog during network spikes |

---

## 4. Computer Networks Measured Results
*(Recorded via `python tools/network_check.py --test-ingest`)*

| Metric | Measured Value | Notes |
|---|---|---|
| `/api/health` RTT (ms) | `[MEASURED_VALUE] ms` | Loopback / LAN HTTP GET |
| `/api/camera/ingest` RTT (ms) | `[MEASURED_VALUE] ms` | Includes `FrameValidator` + EF Core SQL save |
| Empty Frame Payload Size | `[MEASURED_VALUE] bytes` | `schemaVersion: 1`, 0 detections |
| Multi-Detection Payload Size | `[MEASURED_VALUE] bytes` | `[MEASURED_VALUE]` people + `[MEASURED_VALUE]` bags |
| Unauthorized Rejection | `401 Unauthorized` | Verified via missing/invalid `X-Api-Key` |
| Rate Limit Enforcement | `429 Too Many Requests` | Verified via fixed-window limiter |

---

## 5. Machine Learning Baseline & Evaluation Results
*(Recorded via `python tools/baseline_test.py` and `python tools/evaluate_ml.py`)*

### 5.1 Runtime Performance by Scenario
| Scenario | Frames | Processing FPS | Mean Inference (ms) | Avg People Detected | Avg Bags Detected |
|---|---|---|---|---|---|
| `empty_room` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` |
| `one_person` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` |
| `multiple_people` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` |
| `walking_past` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` |
| `low_light` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` |

### 5.2 Labeled Evaluation Metrics (`evaluate_ml.py`)
| Metric | Person Detection | Bag Detection | Seat Occupancy Classification |
|---|---|---|---|
| Precision | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` |
| Recall | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` |
| F1-Score | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` | `[MEASURED_VALUE]` |
| Seat State Accuracy | — | — | `[MEASURED_VALUE]` |

---

## 6. Software Engineering & Verification Summary
- **SQL Verification (`03_tests.sql`):** `[MEASURED_VALUE]` tests passed (`15 PASSED, 0 FAILED`).
- **C# Unit & Integration Tests (`dotnet test GridEye.slnx`):** `[MEASURED_VALUE]` unit tests + `[MEASURED_VALUE]` integration tests passed.
- **Python Unit Tests (`pytest`):** `[MEASURED_VALUE]` tests passed.
- **Privacy Compliance:** Zero facial recognition, ephemeral ByteTrack IDs with TTL expiration, human-verified unattended-item alerts, and secrets excluded via `.gitignore`.
