# GridEye Software Requirements Specification (SRS)

**Project:** GridEye: Camera-Based Library Seat Monitoring System  
**Context:** 3rd Semester University Project (Team of 4)  
**Subjects Integrated:** Data Structures & Algorithms (DSA), Computer Networks (CN), Software Engineering (SE), Machine Learning (ML)

---

## 1. System Purpose
GridEye monitors study-area seat availability using a phone camera (DroidCam) connected over USB or a private local network. A Python ML service detects people and bags with YOLO11n, associates detections with calibrated seat regions, and posts versioned JSON observations over HTTP REST to an ASP.NET Core Web API. The backend applies a time-based hysteresis state machine, persists append-only audit history and snapshots in Microsoft SQL Server, prioritizes unattended-item alerts for staff review, and serves a live and historical web dashboard.

---

## 2. Ethical & Privacy Constraints (What the System Must NOT Do)
- **No Facial Recognition:** The system must never perform facial recognition, store biometric embeddings, or identify specific individuals.
- **Temporary Tracking IDs:** Tracker IDs (ByteTrack) are ephemeral session integers used solely for short-term continuity and are pruned after `GRIDEYE_TRACK_TTL_SECONDS` (default 10s).
- **Observable Activity Only:** GridEye cannot infer whether a student is "studying" or distracted; it only reports observable states (`Free`, `Occupied`, `ItemsLeftBehind`, `Unknown`).
- **Human Verification Required:** Detecting a bag on an empty seat does **not** prove an item was abandoned. The system raises a *"possible unattended item"* alert (`PossibleUnattendedItem`) that library staff must physically or visually verify or dismiss.
- **Private Video Stream:** Camera feeds must remain on USB (ADB tunnel) or a private local network and must never be published to the public internet.
- **No Secrets in Version Control:** Database credentials, `X-Api-Key` values, `.env` files, `appsettings.Development.json`, and real camera URLs must stay out of Git.

---

## 3. User Roles
| Role | Primary Responsibilities & Access |
|---|---|
| **Student** | Views live seat availability counts (`Free` / `Occupied`) and peak/quiet library hours to plan study sessions (read-only public view; no personal data exposed). |
| **Library Staff** | Monitors the live 2D seat map, reviews prioritized `PossibleUnattendedItem` alerts, inspects seat occupancy timelines, and marks alerts as `Verified` or `Dismissed` with resolution notes. |
| **System Admin** | Configures SQL Server, manages API keys (`X-Api-Key`), runs seat calibration (`calibrate_seats.py` / `PUT /api/seats/calibrate`), checks camera/API health (`/api/health`), and runs ML evaluation benchmarks. |

---

## 4. Functional Requirements (FR1–FR14)
| ID | Requirement | Implementing Components | Stage |
|---|---|---|---|
| **FR1** | Use a phone camera (DroidCam over USB or private Wi-Fi) as the video source. | `ml-service/app/camera.py`, `tools/list_cameras.py` | Core |
| **FR2** | Detect people in each video frame using YOLO11n. | `ml-service/app/detector.py` | Core |
| **FR3** | Track people with temporary IDs across frames and forget expired IDs. | `ml-service/app/tracker.py` | Core |
| **FR4** | Define calibrated seat bounding rectangles once per camera. | `ml-service/tools/calibrate_seats.py`, `PUT /api/seats/calibrate` | Core |
| **FR5** | Decide each seat's state: `Free`, `Occupied`, `ItemsLeftBehind`, or `Unknown`. | `OccupancyEngine`, `SeatManager` | Core |
| **FR6** | Detect backpacks, handbags, and suitcases with per-class thresholds. | `ml-service/app/object_detector.py` | Core |
| **FR7** | Generate possible-unattended-item alerts ordered by severity and age. | `OccupancyEngine`, `AlertTriageQueue`, `AlertsController` | Core |
| **FR8** | Store occupancy transition history without overwriting or deleting old records. | `OccupancyEvents`, `TR_OccupancyEvents_PreventModify` trigger | Core |
| **FR9** | Display live seat map, counts (`Free`, `Occupied`, `ItemsLeftBehind`, `Unknown`), and open alerts on a web dashboard. | `wwwroot/index.html`, `js/seatMap.js`, `js/alerts.js` | Core |
| **FR10** | Display historical charts: peak hours, quiet hours, daily usage trend, and timeline. | `UsageAnalytics`, `sp_GetPeakAndQuietHours`, `sp_GetDailyUsageTrend`, `js/charts.js` | Core |
| **FR11** | Allow staff to verify or dismiss alerts with operator ID and notes. | `POST /api/alerts/{id}/verify`, `POST /api/alerts/{id}/dismiss` | Core |
| **FR12** | Email staff when an alert is verified. | Planned notification extension on `AlertsController` | Later Stage |
| **FR13** | Support multiple cameras and study areas. | `StudyAreas`, `Cameras`, UI area/camera dropdown filters | Core / Multi-Cam |
| **FR14** | Staff authentication/login for alert management pages. | Cookie sign-in, hashed passwords, lockout (`AuthController`, `StaffAccounts`) | Core |

---

## 5. Non-Functional Requirements (NFR)
1. **Performance:** Target 5–10+ FPS on a standard laptop using `yolo11n.pt` (`imgsz=416`) with single-pass inference for both people and bags (`detector.py`), and $O(1)$ lookup/counter operations in `SeatManager` and `SlidingWindowStats`.
2. **Reliability:** Automatic exponential-backoff reconnection in `CameraStream` (`camera.py`) and status-aware exponential-backoff retries (`429`, `5xx`, network failures) in `BackendClient` (`backend_client.py`) paired with a bounded drop-oldest queue (`sender.py`).
3. **Stability (Anti-Flicker):** `OccupancyEngine` enforces time-based hysteresis (~5s to confirm `Occupied`, ~10s to confirm `Free`, configurable bag persistence for `ItemsLeftBehind`, timeout for `Unknown`) so single-frame detection noise never flips seat states.
4. **Security:** Constant-time `X-Api-Key` header validation on `POST /api/camera/ingest` (`ApiKeyMiddleware`), strict payload/coordinate/UTC freshness validation (`FrameValidator`), fixed-window rate limiting (`429 Too Many Requests`), and `.gitignore` + environment-based secret management.
5. **Maintainability:** Strict layered separation (`GridEye.Core`, `GridEye.Infrastructure`, `GridEye.Api`, modular `ml-service/app/`, separated `wwwroot/css/` & `wwwroot/js/`), Repository + Unit of Work patterns, and automated unit, integration, and SQL test suites.
6. **Honesty in Evaluation:** Only directly measured FPS, latency, RTT, and precision/recall/F1 metrics produced by `tools/baseline_test.py` and `tools/evaluate_ml.py` may be reported.
