/* ============================================================================
   GridEye: Camera-Based Library Seat Monitoring System
   Script:  04_demo_data.sql
   Purpose: Populates realistic multi-day occupancy events, periodic snapshots,
            and sample alerts for testing dashboard live status and charts.
            Idempotent: skips insertion if demo telemetry already exists.
   Target:  Microsoft SQL Server (SSMS / sqlcmd)
   ============================================================================ */

SET NOCOUNT ON;
GO

USE [GridEyeDb];
GO

DECLARE @StudyAreaId INT;
SELECT @StudyAreaId = StudyAreaId
FROM dbo.StudyAreas
WHERE AreaCode = N'MAIN_HALL';

IF @StudyAreaId IS NULL
BEGIN
    RAISERROR('Baseline seed data missing. Run 02_seed.sql before 04_demo_data.sql.', 16, 1);
    RETURN;
END;

IF EXISTS (SELECT 1 FROM dbo.OccupancySnapshots WHERE CameraId = N'CAM01')
   OR EXISTS (SELECT 1 FROM dbo.OccupancyEvents WHERE CameraId = N'CAM01')
BEGIN
    PRINT 'Demo telemetry already present in GridEyeDb. Skipping 04_demo_data.sql.';
    RETURN;
END;

DECLARE @NowUtc DATETIME2(3) = SYSUTCDATETIME();
DECLARE @BaseDayUtc DATETIME2(3) = DATEADD(DAY, -4, DATEADD(DAY, DATEDIFF(DAY, 0, @NowUtc), 0));

/* ----------------------------------------------------------------------------
   1. Multi-Day Hourly Occupancy Snapshots (5 days, library hours 08:00 - 21:00)
   Simulates realistic library patterns:
     - Quiet: 08:00-09:00, 20:00-21:00
     - Moderate: 10:00, 16:00-19:00
     - Peak: 11:00-15:00
   ---------------------------------------------------------------------------- */
DECLARE @DayOffset INT = 0;
DECLARE @HourSlot INT;
DECLARE @Occupied INT;
DECLARE @ItemsLeft INT;
DECLARE @Free INT;
DECLARE @PeopleDet INT;
DECLARE @BagsDet INT;
DECLARE @FrameNum BIGINT = 1000;
DECLARE @RecordedAt DATETIME2(3);

WHILE @DayOffset <= 4
BEGIN
    SET @HourSlot = 8;

    WHILE @HourSlot <= 21
    BEGIN
        SET @RecordedAt = DATEADD(HOUR, @HourSlot, DATEADD(DAY, @DayOffset, @BaseDayUtc));

        -- Skip future timestamps on the current day
        IF @RecordedAt <= @NowUtc
        BEGIN
            -- Realistic occupancy curve across 6 total seats
            SET @Occupied = CASE
                WHEN @HourSlot IN (8, 21)       THEN 1
                WHEN @HourSlot IN (9, 20)       THEN 2
                WHEN @HourSlot IN (10, 17, 18, 19) THEN 3 + (@DayOffset % 2)
                WHEN @HourSlot IN (11, 15, 16)  THEN 4 + (@DayOffset % 2)
                WHEN @HourSlot IN (12, 13, 14)  THEN 5 + (CASE WHEN @DayOffset IN (1, 3) THEN 1 ELSE 0 END)
                ELSE 2
            END;

            IF @Occupied > 6 SET @Occupied = 6;

            -- Occasional unattended item slot during midday transitions
            SET @ItemsLeft = CASE
                WHEN @HourSlot IN (12, 16) AND @Occupied < 6 THEN 1
                ELSE 0
            END;

            SET @Free = 6 - @Occupied - @ItemsLeft;
            SET @PeopleDet = @Occupied;
            SET @BagsDet = (@Occupied / 2) + @ItemsLeft;
            SET @FrameNum += 1800;

            INSERT INTO dbo.OccupancySnapshots
            (
                CameraId, StudyAreaId, TotalSeats, OccupiedCount, FreeCount,
                ItemsLeftBehindCount, UnknownCount, PeopleDetected, BagsDetected,
                FrameNumber, RecordedAtUtc
            )
            VALUES
            (
                N'CAM01', @StudyAreaId, 6, @Occupied, @Free,
                @ItemsLeft, 0, @PeopleDet, @BagsDet,
                @FrameNum, @RecordedAt
            );

            -- Second sample at :30 past the hour for smoother intra-hour analytics
            IF DATEADD(MINUTE, 30, @RecordedAt) <= @NowUtc
            BEGIN
                SET @FrameNum += 1800;
                INSERT INTO dbo.OccupancySnapshots
                (
                    CameraId, StudyAreaId, TotalSeats, OccupiedCount, FreeCount,
                    ItemsLeftBehindCount, UnknownCount, PeopleDetected, BagsDetected,
                    FrameNumber, RecordedAtUtc
                )
                VALUES
                (
                    N'CAM01', @StudyAreaId, 6, @Occupied, @Free,
                    @ItemsLeft, 0, @PeopleDet, @BagsDet,
                    @FrameNum, DATEADD(MINUTE, 30, @RecordedAt)
                );
            END;
        END;

        SET @HourSlot += 1;
    END;

    SET @DayOffset += 1;
END;

/* ----------------------------------------------------------------------------
   2. Append-Only Seat State Transition History (OccupancyEvents)
   ---------------------------------------------------------------------------- */
INSERT INTO dbo.OccupancyEvents
    (SeatId, CameraId, PreviousStatus, NewStatus, Confidence, FrameNumber, Reason, RecordedAtUtc)
VALUES
    -- Day -2 activity
    (N'A1', N'CAM01', N'Unknown', N'Free',            0.960, 12000, N'Camera online; seat unobstructed',           DATEADD(HOUR, -48, @NowUtc)),
    (N'A1', N'CAM01', N'Free',    N'Occupied',        0.942, 12450, N'Person overlap confirmed (5s hysteresis)',   DATEADD(HOUR, -46, @NowUtc)),
    (N'A1', N'CAM01', N'Occupied',N'ItemsLeftBehind', 0.895, 16200, N'Person departed; backpack persisted',        DATEADD(HOUR, -44, @NowUtc)),
    (N'A1', N'CAM01', N'ItemsLeftBehind', N'Occupied',0.931, 17100, N'Person returned to seat',                    DATEADD(HOUR, -43, @NowUtc)),
    (N'A1', N'CAM01', N'Occupied',N'Free',            0.955, 21000, N'No person or bag for 10s hysteresis',        DATEADD(HOUR, -41, @NowUtc)),

    -- Day -1 activity
    (N'A2', N'CAM01', N'Unknown', N'Free',            0.970, 30100, N'Camera online; seat unobstructed',           DATEADD(HOUR, -26, @NowUtc)),
    (N'A2', N'CAM01', N'Free',    N'Occupied',        0.918, 31500, N'Person overlap confirmed (5s hysteresis)',   DATEADD(HOUR, -24, @NowUtc)),
    (N'A2', N'CAM01', N'Occupied',N'Free',            0.940, 38900, N'No person or bag for 10s hysteresis',        DATEADD(HOUR, -21, @NowUtc)),

    (N'A3', N'CAM01', N'Unknown', N'Free',            0.965, 30105, N'Camera online; seat unobstructed',           DATEADD(HOUR, -26, @NowUtc)),
    (N'A3', N'CAM01', N'Free',    N'Occupied',        0.951, 32400, N'Person overlap confirmed (5s hysteresis)',   DATEADD(HOUR, -23, @NowUtc)),
    (N'A3', N'CAM01', N'Occupied',N'ItemsLeftBehind', 0.884, 39100, N'Person departed; handbag remained on desk',  DATEADD(HOUR, -20, @NowUtc)),

    -- Recent / Today live state setup
    (N'A1', N'CAM01', N'Free',    N'Occupied',        0.948, 84200, N'Person overlap confirmed (5s hysteresis)',   DATEADD(MINUTE, -45, @NowUtc)),
    (N'A2', N'CAM01', N'Free',    N'Occupied',        0.932, 84500, N'Person overlap confirmed (5s hysteresis)',   DATEADD(MINUTE, -35, @NowUtc)),
    (N'A3', N'CAM01', N'ItemsLeftBehind', N'Free',    0.950, 84900, N'Staff cleared desk; no person or bag',       DATEADD(MINUTE, -30, @NowUtc)),
    (N'A4', N'CAM01', N'Unknown', N'Free',            0.962, 85100, N'Seat clear',                                 DATEADD(MINUTE, -25, @NowUtc)),
    (N'A5', N'CAM01', N'Unknown', N'Occupied',        0.912, 85400, N'Person overlap confirmed (5s hysteresis)',   DATEADD(MINUTE, -20, @NowUtc)),
    (N'A5', N'CAM01', N'Occupied',N'ItemsLeftBehind', 0.904, 86800, N'Person absent; backpack detected > 60s',     DATEADD(MINUTE, -8,  @NowUtc)),
    (N'A6', N'CAM01', N'Unknown', N'Free',            0.971, 86900, N'Seat clear',                                 DATEADD(MINUTE, -5,  @NowUtc));

/* ----------------------------------------------------------------------------
   3. Synchronize Current Seat States & Camera Heartbeat for Live Dashboard
   ---------------------------------------------------------------------------- */
UPDATE dbo.Cameras
SET Status           = N'Online',
    LastHeartbeatUtc = @NowUtc
WHERE CameraId = N'CAM01';

UPDATE dbo.Seats SET CurrentStatus = N'Occupied',        StatusChangedAtUtc = DATEADD(MINUTE, -45, @NowUtc), LastUpdatedUtc = @NowUtc WHERE SeatId = N'A1';
UPDATE dbo.Seats SET CurrentStatus = N'Occupied',        StatusChangedAtUtc = DATEADD(MINUTE, -35, @NowUtc), LastUpdatedUtc = @NowUtc WHERE SeatId = N'A2';
UPDATE dbo.Seats SET CurrentStatus = N'Free',            StatusChangedAtUtc = DATEADD(MINUTE, -30, @NowUtc), LastUpdatedUtc = @NowUtc WHERE SeatId = N'A3';
UPDATE dbo.Seats SET CurrentStatus = N'Free',            StatusChangedAtUtc = DATEADD(MINUTE, -25, @NowUtc), LastUpdatedUtc = @NowUtc WHERE SeatId = N'A4';
UPDATE dbo.Seats SET CurrentStatus = N'ItemsLeftBehind', StatusChangedAtUtc = DATEADD(MINUTE, -8,  @NowUtc), LastUpdatedUtc = @NowUtc WHERE SeatId = N'A5';
UPDATE dbo.Seats SET CurrentStatus = N'Free',            StatusChangedAtUtc = DATEADD(MINUTE, -5,  @NowUtc), LastUpdatedUtc = @NowUtc WHERE SeatId = N'A6';

-- Latest live snapshot matching the current seat counts (2 Occupied, 3 Free, 1 ItemsLeftBehind)
INSERT INTO dbo.OccupancySnapshots
(
    CameraId, StudyAreaId, TotalSeats, OccupiedCount, FreeCount,
    ItemsLeftBehindCount, UnknownCount, PeopleDetected, BagsDetected,
    FrameNumber, RecordedAtUtc
)
VALUES
(
    N'CAM01', @StudyAreaId, 6, 2, 3,
    1, 0, 2, 2,
    87050, @NowUtc
);

/* ----------------------------------------------------------------------------
   4. Sample Alerts (Historical Verified/Dismissed + Active Open/Acknowledged)
   ---------------------------------------------------------------------------- */
INSERT INTO dbo.Alerts
(
    SeatId, CameraId, AlertType, Severity, SeverityScore, Status,
    Description, DetectedItemClass, Confidence, RecordedAtUtc,
    VerifiedBy, VerifiedAtUtc, ResolutionNotes
)
VALUES
(
    N'A1', N'CAM01', N'PossibleUnattendedItem', N'Medium', 2, N'Dismissed',
    N'Possible unattended backpack observed at Desk A1 for 75s.',
    N'backpack', 0.895, DATEADD(HOUR, -44, @NowUtc),
    N'staff.amina', DATEADD(MINUTE, 4, DATEADD(HOUR, -44, @NowUtc)),
    N'Student returned from bookshelf; false alarm.'
),
(
    N'A3', N'CAM01', N'PossibleUnattendedItem', N'High', 3, N'Verified',
    N'Possible unattended handbag observed at Desk A3 for 180s.',
    N'handbag', 0.884, DATEADD(HOUR, -20, @NowUtc),
    N'staff.bilal', DATEADD(MINUTE, 6, DATEADD(HOUR, -20, @NowUtc)),
    N'Secured item at library lost-and-found desk.'
),
(
    N'A5', N'CAM01', N'PossibleUnattendedItem', N'High', 3, N'Open',
    N'Possible unattended backpack detected at Desk A5; occupant absent for over 8 minutes.',
    N'backpack', 0.904, DATEADD(MINUTE, -8, @NowUtc),
    NULL, NULL, NULL
),
(
    N'A4', N'CAM01', N'PossibleUnattendedItem', N'Low', 1, N'Acknowledged',
    N'Possible unattended suitcase near Desk A4 aisle edge.',
    N'suitcase', 0.782, DATEADD(MINUTE, -14, @NowUtc),
    N'staff.amina', DATEADD(MINUTE, -10, @NowUtc),
    N'Checking floor CCTV / walking over to verify.'
);

PRINT 'GridEyeDb demo data inserted successfully.';
GO
