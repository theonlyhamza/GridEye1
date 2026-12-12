/* ============================================================================
   GridEye: Camera-Based Library Seat Monitoring System
   Script:  06_useful_queries.sql
   Purpose: Diagnostic and analytics queries for SSMS inspection & demo.
   Target:  Microsoft SQL Server (SSMS / sqlcmd)
   ============================================================================ */

USE [GridEyeDb];
GO

-- 1. Live seat map & current state per seat
SELECT
    SeatId,
    Label,
    CurrentStatus,
    SecondsInCurrentState,
    CameraId,
    CameraStatus,
    StudyAreaName,
    LastUpdatedUtc
FROM dbo.vw_LiveSeatStatus
ORDER BY SeatId;
GO

-- 2. Live occupancy summary counts (Occupied / Free / ItemsLeftBehind / Unknown)
SELECT
    StudyAreaName,
    COUNT(*) AS TotalSeats,
    SUM(CASE WHEN CurrentStatus = N'Occupied'        THEN 1 ELSE 0 END) AS OccupiedCount,
    SUM(CASE WHEN CurrentStatus = N'Free'            THEN 1 ELSE 0 END) AS FreeCount,
    SUM(CASE WHEN CurrentStatus = N'ItemsLeftBehind' THEN 1 ELSE 0 END) AS ItemsLeftBehindCount,
    SUM(CASE WHEN CurrentStatus = N'Unknown'         THEN 1 ELSE 0 END) AS UnknownCount
FROM dbo.vw_LiveSeatStatus
GROUP BY StudyAreaName;
GO

-- 3. Active alerts triage queue (highest severity first, then oldest)
SELECT
    AlertId,
    SeatId,
    SeatLabel,
    AlertType,
    Severity,
    SeverityScore,
    Status,
    DetectedItemClass,
    Confidence,
    AgeMinutes,
    Description,
    RecordedAtUtc
FROM dbo.vw_OpenAlertsTriage
ORDER BY SeverityScore DESC, RecordedAtUtc ASC;
GO

-- 4. Top 3 Peak Hours and Top 3 Quiet Hours over the past 7 days
EXEC dbo.sp_GetPeakAndQuietHours @TopK = 3;
GO

-- 5. Daily usage trend over the past 7 days
EXEC dbo.sp_GetDailyUsageTrend @Days = 7;
GO

-- 6. Hourly breakdown from summary view
SELECT
    UsageDateUtc,
    HourOfDayUtc,
    StudyAreaName,
    SnapshotCount,
    AvgOccupiedSeats,
    PeakOccupiedSeats,
    CAST(AvgUtilizationPct AS DECIMAL(6,2)) AS AvgUtilizationPct
FROM dbo.vw_HourlyOccupancySummary
ORDER BY UsageDateUtc DESC, HourOfDayUtc ASC;
GO

-- 7. Full append-only occupancy audit trail (most recent 25 transitions)
SELECT TOP (25)
    EventId,
    SeatId,
    CameraId,
    PreviousStatus,
    NewStatus,
    Confidence,
    FrameNumber,
    Reason,
    RecordedAtUtc
FROM dbo.OccupancyEvents
ORDER BY RecordedAtUtc DESC, EventId DESC;
GO

-- 8. Camera health & heartbeat status
SELECT
    c.CameraId,
    c.Name,
    sa.Name AS StudyAreaName,
    c.Status,
    c.FrameWidth,
    c.FrameHeight,
    c.LastHeartbeatUtc,
    DATEDIFF(SECOND, c.LastHeartbeatUtc, SYSUTCDATETIME()) AS SecondsSinceLastHeartbeat
FROM dbo.Cameras AS c
INNER JOIN dbo.StudyAreas AS sa
    ON c.StudyAreaId = sa.StudyAreaId;
GO

-- 9. Staff alert response & verification turnaround metrics
SELECT
    Status,
    COUNT(*) AS AlertCount,
    AVG(CAST(DATEDIFF(SECOND, RecordedAtUtc, VerifiedAtUtc) AS DECIMAL(10,2))) AS AvgResponseSeconds
FROM dbo.Alerts
WHERE VerifiedAtUtc IS NOT NULL
GROUP BY Status;
GO
