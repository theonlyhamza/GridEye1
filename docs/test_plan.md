# GridEye Verification & Test Plan

## 1. Test Layers & Execution Matrix

| Layer | Runner / Script | Scope Covered | Pass Criteria |
|---|---|---|---|
| **Database (SQL Server)** | `database/03_tests.sql` | 6 tables, FKs, `CHECK` constraints, `TR_OccupancyEvents_PreventModify` (`INSTEAD OF UPDATE, DELETE`), views, and stored procedures | `15 PASSED, 0 FAILED` |
| **C# Unit Tests** | `dotnet test tests/GridEye.UnitTests` | `SeatManager` $O(1)$ counters, `OccupancyEngine` hysteresis & anti-flicker, `SlidingWindowStats` deque, `AlertTriageQueue` heap, `UsageAnalytics` top-$k$ heaps | `25/25` passing |
| **C# Integration Tests** | `dotnet test tests/GridEye.IntegrationTests` | `WebApplicationFactory` HTTP pipeline (`200`, `400`, `401`, `404`, `409`, `429`), Swagger, correlation IDs, ingest → alert → verify | `6/6` passing |
| **Python Unit Tests** | `python -m pytest` (`ml-service/tests/`) | `schemas.py`, `seat_association.py`, `sender.py` / `backend_client.py` retry policy, `camera.py`, `tracker.py`, `evaluate_ml.py` | All tests passing |
| **Live End-to-End** | API + `main.py` + Browser UI | Live DroidCam frame → YOLO11n → SQL Server persistence → Dashboard seat map & Chart.js updates | Seat transitions without flicker; alerts verifiable |

---

## 2. HTTP Status Code Verification Matrix (CN)
| Code | Trigger Condition | Endpoint(s) | Client Retry Policy |
|---|---|---|---|
| `200 OK` | Valid request / healthy DB | All endpoints | None (success) |
| `400 Bad Request` | Bad `schemaVersion`, negative `frameNumber`, non-UTC timestamp, invalid box | `POST /api/camera/ingest`, `PUT /api/seats/calibrate` | **Never retry** |
| `401 Unauthorized` | Missing or wrong `X-Api-Key` header | `POST /api/camera/ingest` | **Never retry** |
| `404 Not Found` | Unknown `cameraId`, unknown `seatId`, or missing `alertId` | `/api/camera/ingest`, `/api/seats/*`, `/api/alerts/*` | **Never retry** |
| `409 Conflict` | Re-verifying/dismissing an already finalized alert | `POST /api/alerts/{id}/verify`, `dismiss` | **Never retry** |
| `429 Too Many Requests` | Fixed-window ingestion quota exceeded | `POST /api/camera/ingest` | **Retry with backoff** |
| `503 Service Unavailable` | SQL Server unreachable or server API key unconfigured | `GET /api/health`, `/api/camera/ingest` | **Retry with backoff** |

---

## 3. Live Camera & ML Evaluation Scenarios (Section 15)
Run `ml-service/tools/baseline_test.py --scenario <name>` and `ml-service/tools/evaluate_ml.py` across these standardized scenarios:
1. `empty_room`: Zero people, zero bags — verifies false positive rate and baseline FPS.
2. `one_person`: Single seated person across >10s — verifies `Free -> Occupied` hysteresis (~5s).
3. `multiple_people`: Multiple seats occupied concurrently — verifies count accuracy and multi-seat tracking.
4. `walking_past`: Person walks past seats without sitting — verifies anti-flicker (stays `Free`).
5. `occlusion`: Partial desk/person overlap — measures confidence drop and seat assignment stability.
6. `low_light`: Dim reading room — tests confidence thresholds and `Unknown` fallback when evidence degrades.
7. `unattended_bag`: Person sits, leaves backpack, departs — verifies `Occupied -> ItemsLeftBehind` + staff alert triage.
