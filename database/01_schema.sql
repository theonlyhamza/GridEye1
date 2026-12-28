/* ============================================================================
   GridEye: Camera-Based Library Seat Monitoring System
   Script:  01_schema.sql
   Purpose: Creates GridEyeDb database, core tables, constraints, indexes,
            append-only audit trigger, analytics views, and stored procedures.
   Target:  Microsoft SQL Server (SSMS / sqlcmd)
   ============================================================================ */

SET NOCOUNT ON;
GO

IF DB_ID(N'GridEyeDb') IS NULL
BEGIN
    CREATE DATABASE [GridEyeDb];
END;
GO

USE [GridEyeDb];
GO

/* ============================================================================
   1. TABLES
   ============================================================================ */

-- 1.1 StudyAreas: Library zones or rooms monitored by one or more cameras
IF OBJECT_ID(N'dbo.StudyAreas', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StudyAreas
    (
        StudyAreaId   INT           IDENTITY(1,1) NOT NULL,
        AreaCode      NVARCHAR(32)  NOT NULL,
        Name          NVARCHAR(100) NOT NULL,
        Floor         NVARCHAR(50)  NULL,
        Capacity      INT           NOT NULL CONSTRAINT DF_StudyAreas_Capacity DEFAULT (0),
        IsActive      BIT           NOT NULL CONSTRAINT DF_StudyAreas_IsActive DEFAULT (1),
        CreatedAtUtc  DATETIME2(3)  NOT NULL CONSTRAINT DF_StudyAreas_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT PK_StudyAreas PRIMARY KEY CLUSTERED (StudyAreaId),
        CONSTRAINT UQ_StudyAreas_AreaCode UNIQUE (AreaCode),
        CONSTRAINT CK_StudyAreas_Capacity CHECK (Capacity >= 0)
    );
END;
GO

-- 1.2 Cameras: Physical or USB/DroidCam video sources assigned to a study area
IF OBJECT_ID(N'dbo.Cameras', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Cameras
    (
        CameraId             NVARCHAR(32)  NOT NULL,
        StudyAreaId          INT           NOT NULL,
        Name                 NVARCHAR(100) NOT NULL,
        LocationDescription  NVARCHAR(200) NULL,
        FrameWidth           INT           NOT NULL CONSTRAINT DF_Cameras_FrameWidth DEFAULT (640),
        FrameHeight          INT           NOT NULL CONSTRAINT DF_Cameras_FrameHeight DEFAULT (480),
        Status               NVARCHAR(20)  NOT NULL CONSTRAINT DF_Cameras_Status DEFAULT (N'Offline'),
        LastHeartbeatUtc     DATETIME2(3)  NULL,
        CreatedAtUtc         DATETIME2(3)  NOT NULL CONSTRAINT DF_Cameras_CreatedAtUtc DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT PK_Cameras PRIMARY KEY CLUSTERED (CameraId),
        CONSTRAINT FK_Cameras_StudyAreas FOREIGN KEY (StudyAreaId)
            REFERENCES dbo.StudyAreas (StudyAreaId),
        CONSTRAINT CK_Cameras_FrameDimensions CHECK (FrameWidth > 0 AND FrameHeight > 0),
        CONSTRAINT CK_Cameras_Status CHECK (Status IN (N'Online', N'Offline', N'Degraded', N'Maintenance'))
    );
END;
GO

-- 1.3 Seats: Calibrated seat bounding rectangles and current state
IF OBJECT_ID(N'dbo.Seats', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Seats
    (
        SeatId              NVARCHAR(32)  NOT NULL,
        StudyAreaId         INT           NOT NULL,
        CameraId            NVARCHAR(32)  NOT NULL,
        Label               NVARCHAR(50)  NOT NULL,
        RectX               INT           NOT NULL,
        RectY               INT           NOT NULL,
        RectWidth           INT           NOT NULL,
        RectHeight          INT           NOT NULL,
        NormX               DECIMAL(6,5)  NULL,
        NormY               DECIMAL(6,5)  NULL,
        NormWidth           DECIMAL(6,5)  NULL,
        NormHeight          DECIMAL(6,5)  NULL,
        CurrentStatus       NVARCHAR(32)  NOT NULL CONSTRAINT DF_Seats_CurrentStatus DEFAULT (N'Unknown'),
        StatusChangedAtUtc  DATETIME2(3)  NOT NULL CONSTRAINT DF_Seats_StatusChangedAtUtc DEFAULT (SYSUTCDATETIME()),
        LastUpdatedUtc      DATETIME2(3)  NOT NULL CONSTRAINT DF_Seats_LastUpdatedUtc DEFAULT (SYSUTCDATETIME()),
        IsActive            BIT           NOT NULL CONSTRAINT DF_Seats_IsActive DEFAULT (1),

        CONSTRAINT PK_Seats PRIMARY KEY CLUSTERED (SeatId),
        CONSTRAINT FK_Seats_StudyAreas FOREIGN KEY (StudyAreaId)
            REFERENCES dbo.StudyAreas (StudyAreaId),
        CONSTRAINT FK_Seats_Cameras FOREIGN KEY (CameraId)
            REFERENCES dbo.Cameras (CameraId),
        CONSTRAINT CK_Seats_Rect CHECK (RectX >= 0 AND RectY >= 0 AND RectWidth > 0 AND RectHeight > 0),
        CONSTRAINT CK_Seats_NormRect CHECK (
            (NormX IS NULL AND NormY IS NULL AND NormWidth IS NULL AND NormHeight IS NULL)
            OR (
                NormX >= 0.00000 AND NormX <= 1.00000
                AND NormY >= 0.00000 AND NormY <= 1.00000
                AND NormWidth > 0.00000 AND NormWidth <= 1.00000
                AND NormHeight > 0.00000 AND NormHeight <= 1.00000
            )
        ),
        CONSTRAINT CK_Seats_CurrentStatus CHECK (
            CurrentStatus IN (N'Free', N'Occupied', N'ItemsLeftBehind', N'Unknown')
        )
    );
END;
GO

-- 1.4 OccupancyEvents: Append-only historical log of confirmed seat transitions
IF OBJECT_ID(N'dbo.OccupancyEvents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.OccupancyEvents
    (
        EventId         BIGINT        IDENTITY(1,1) NOT NULL,
        SeatId          NVARCHAR(32)  NOT NULL,
        CameraId        NVARCHAR(32)  NOT NULL,
        PreviousStatus  NVARCHAR(32)  NOT NULL,
        NewStatus       NVARCHAR(32)  NOT NULL,
        Confidence      DECIMAL(4,3)  NULL,
        FrameNumber     BIGINT        NULL,
        Reason          NVARCHAR(200) NULL,
        RecordedAtUtc   DATETIME2(3)  NOT NULL CONSTRAINT DF_OccupancyEvents_RecordedAtUtc DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT PK_OccupancyEvents PRIMARY KEY CLUSTERED (EventId),
        CONSTRAINT FK_OccupancyEvents_Seats FOREIGN KEY (SeatId)
            REFERENCES dbo.Seats (SeatId),
        CONSTRAINT FK_OccupancyEvents_Cameras FOREIGN KEY (CameraId)
            REFERENCES dbo.Cameras (CameraId),
        CONSTRAINT CK_OccupancyEvents_PreviousStatus CHECK (
            PreviousStatus IN (N'Free', N'Occupied', N'ItemsLeftBehind', N'Unknown')
        ),
        CONSTRAINT CK_OccupancyEvents_NewStatus CHECK (
            NewStatus IN (N'Free', N'Occupied', N'ItemsLeftBehind', N'Unknown')
        ),
        CONSTRAINT CK_OccupancyEvents_StateChanged CHECK (PreviousStatus <> NewStatus),
        CONSTRAINT CK_OccupancyEvents_Confidence CHECK (
            Confidence IS NULL OR (Confidence >= 0.000 AND Confidence <= 1.000)
        ),
        CONSTRAINT CK_OccupancyEvents_FrameNumber CHECK (
            FrameNumber IS NULL OR FrameNumber >= 0
        )
    );
END;
GO

-- 1.5 OccupancySnapshots: Periodic aggregate counts & telemetry per camera/area
IF OBJECT_ID(N'dbo.OccupancySnapshots', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.OccupancySnapshots
    (
        SnapshotId            BIGINT       IDENTITY(1,1) NOT NULL,
        CameraId              NVARCHAR(32) NOT NULL,
        StudyAreaId           INT          NOT NULL,
        TotalSeats            INT          NOT NULL,
        OccupiedCount         INT          NOT NULL,
        FreeCount             INT          NOT NULL,
        ItemsLeftBehindCount  INT          NOT NULL CONSTRAINT DF_OccupancySnapshots_ItemsLeftBehind DEFAULT (0),
        UnknownCount          INT          NOT NULL CONSTRAINT DF_OccupancySnapshots_Unknown DEFAULT (0),
        PeopleDetected        INT          NOT NULL CONSTRAINT DF_OccupancySnapshots_PeopleDetected DEFAULT (0),
        BagsDetected          INT          NOT NULL CONSTRAINT DF_OccupancySnapshots_BagsDetected DEFAULT (0),
        FrameNumber           BIGINT       NULL,
        RecordedAtUtc         DATETIME2(3) NOT NULL CONSTRAINT DF_OccupancySnapshots_RecordedAtUtc DEFAULT (SYSUTCDATETIME()),

        CONSTRAINT PK_OccupancySnapshots PRIMARY KEY CLUSTERED (SnapshotId),
        CONSTRAINT FK_OccupancySnapshots_Cameras FOREIGN KEY (CameraId)
            REFERENCES dbo.Cameras (CameraId),
        CONSTRAINT FK_OccupancySnapshots_StudyAreas FOREIGN KEY (StudyAreaId)
            REFERENCES dbo.StudyAreas (StudyAreaId),
        CONSTRAINT CK_OccupancySnapshots_CountsNonNegative CHECK (
            TotalSeats >= 0
            AND OccupiedCount >= 0
            AND FreeCount >= 0
            AND ItemsLeftBehindCount >= 0
            AND UnknownCount >= 0
            AND PeopleDetected >= 0
            AND BagsDetected >= 0
        ),
        CONSTRAINT CK_OccupancySnapshots_CountSum CHECK (
            (OccupiedCount + FreeCount + ItemsLeftBehindCount + UnknownCount) = TotalSeats
        ),
        CONSTRAINT CK_OccupancySnapshots_FrameNumber CHECK (
            FrameNumber IS NULL OR FrameNumber >= 0
        )
    );
END;
GO

-- 1.6 Alerts: Possible unattended item & operational alerts for staff review
IF OBJECT_ID(N'dbo.Alerts', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Alerts
    (
        AlertId            BIGINT        IDENTITY(1,1) NOT NULL,
        SeatId             NVARCHAR(32)  NOT NULL,
        CameraId           NVARCHAR(32)  NOT NULL,
        AlertType          NVARCHAR(50)  NOT NULL CONSTRAINT DF_Alerts_AlertType DEFAULT (N'PossibleUnattendedItem'),
        Severity           NVARCHAR(20)  NOT NULL CONSTRAINT DF_Alerts_Severity DEFAULT (N'Medium'),
        SeverityScore      TINYINT       NOT NULL CONSTRAINT DF_Alerts_SeverityScore DEFAULT (2),
        Status             NVARCHAR(20)  NOT NULL CONSTRAINT DF_Alerts_Status DEFAULT (N'Open'),
        Description        NVARCHAR(300) NOT NULL,
        DetectedItemClass  NVARCHAR(50)  NULL,
        Confidence         DECIMAL(4,3)  NULL,
        RecordedAtUtc      DATETIME2(3)  NOT NULL CONSTRAINT DF_Alerts_RecordedAtUtc DEFAULT (SYSUTCDATETIME()),
        VerifiedBy         NVARCHAR(100) NULL,
        VerifiedAtUtc      DATETIME2(3)  NULL,
        ResolutionNotes    NVARCHAR(300) NULL,

        CONSTRAINT PK_Alerts PRIMARY KEY CLUSTERED (AlertId),
        CONSTRAINT FK_Alerts_Seats FOREIGN KEY (SeatId)
            REFERENCES dbo.Seats (SeatId),
        CONSTRAINT FK_Alerts_Cameras FOREIGN KEY (CameraId)
            REFERENCES dbo.Cameras (CameraId),
        CONSTRAINT CK_Alerts_AlertType CHECK (
            AlertType IN (N'PossibleUnattendedItem', N'CameraOffline', N'LowConfidence', N'ManualFlag')
        ),
        CONSTRAINT CK_Alerts_Severity CHECK (
            Severity IN (N'Low', N'Medium', N'High', N'Critical')
        ),
        CONSTRAINT CK_Alerts_SeverityScore CHECK (SeverityScore BETWEEN 1 AND 4),
        CONSTRAINT CK_Alerts_Status CHECK (
            Status IN (N'Open', N'Acknowledged', N'Verified', N'Dismissed', N'Resolved')
        ),
        CONSTRAINT CK_Alerts_DetectedItemClass CHECK (
            DetectedItemClass IS NULL OR DetectedItemClass IN (N'backpack', N'handbag', N'suitcase', N'other')
        ),
        CONSTRAINT CK_Alerts_Confidence CHECK (
            Confidence IS NULL OR (Confidence >= 0.000 AND Confidence <= 1.000)
        )
    );
END;
GO

/* ============================================================================
   2. INDEXES
   ============================================================================ */

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Cameras_StudyAreaId_Status' AND object_id = OBJECT_ID(N'dbo.Cameras'))
    CREATE NONCLUSTERED INDEX IX_Cameras_StudyAreaId_Status
    ON dbo.Cameras (StudyAreaId, Status);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Seats_CameraId_CurrentStatus' AND object_id = OBJECT_ID(N'dbo.Seats'))
    CREATE NONCLUSTERED INDEX IX_Seats_CameraId_CurrentStatus
    ON dbo.Seats (CameraId, CurrentStatus)
    INCLUDE (StudyAreaId, Label, LastUpdatedUtc, IsActive);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Seats_StudyAreaId' AND object_id = OBJECT_ID(N'dbo.Seats'))
    CREATE NONCLUSTERED INDEX IX_Seats_StudyAreaId
    ON dbo.Seats (StudyAreaId, IsActive);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OccupancyEvents_SeatId_RecordedAtUtc' AND object_id = OBJECT_ID(N'dbo.OccupancyEvents'))
    CREATE NONCLUSTERED INDEX IX_OccupancyEvents_SeatId_RecordedAtUtc
    ON dbo.OccupancyEvents (SeatId, RecordedAtUtc DESC)
    INCLUDE (PreviousStatus, NewStatus, CameraId);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OccupancyEvents_CameraId_RecordedAtUtc' AND object_id = OBJECT_ID(N'dbo.OccupancyEvents'))
    CREATE NONCLUSTERED INDEX IX_OccupancyEvents_CameraId_RecordedAtUtc
    ON dbo.OccupancyEvents (CameraId, RecordedAtUtc DESC);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OccupancyEvents_RecordedAtUtc' AND object_id = OBJECT_ID(N'dbo.OccupancyEvents'))
    CREATE NONCLUSTERED INDEX IX_OccupancyEvents_RecordedAtUtc
    ON dbo.OccupancyEvents (RecordedAtUtc DESC)
    INCLUDE (SeatId, NewStatus);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OccupancySnapshots_CameraId_RecordedAtUtc' AND object_id = OBJECT_ID(N'dbo.OccupancySnapshots'))
    CREATE NONCLUSTERED INDEX IX_OccupancySnapshots_CameraId_RecordedAtUtc
    ON dbo.OccupancySnapshots (CameraId, RecordedAtUtc DESC)
    INCLUDE (TotalSeats, OccupiedCount, FreeCount, ItemsLeftBehindCount);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OccupancySnapshots_StudyAreaId_RecordedAtUtc' AND object_id = OBJECT_ID(N'dbo.OccupancySnapshots'))
    CREATE NONCLUSTERED INDEX IX_OccupancySnapshots_StudyAreaId_RecordedAtUtc
    ON dbo.OccupancySnapshots (StudyAreaId, RecordedAtUtc DESC)
    INCLUDE (TotalSeats, OccupiedCount, FreeCount, ItemsLeftBehindCount);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OccupancySnapshots_RecordedAtUtc' AND object_id = OBJECT_ID(N'dbo.OccupancySnapshots'))
    CREATE NONCLUSTERED INDEX IX_OccupancySnapshots_RecordedAtUtc
    ON dbo.OccupancySnapshots (RecordedAtUtc DESC)
    INCLUDE (StudyAreaId, TotalSeats, OccupiedCount, FreeCount);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Alerts_Status_Severity_RecordedAtUtc' AND object_id = OBJECT_ID(N'dbo.Alerts'))
    CREATE NONCLUSTERED INDEX IX_Alerts_Status_Severity_RecordedAtUtc
    ON dbo.Alerts (Status, SeverityScore DESC, RecordedAtUtc DESC)
    INCLUDE (SeatId, CameraId, AlertType, Description);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Alerts_SeatId_RecordedAtUtc' AND object_id = OBJECT_ID(N'dbo.Alerts'))
    CREATE NONCLUSTERED INDEX IX_Alerts_SeatId_RecordedAtUtc
    ON dbo.Alerts (SeatId, RecordedAtUtc DESC);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Alerts_CameraId_RecordedAtUtc' AND object_id = OBJECT_ID(N'dbo.Alerts'))
    CREATE NONCLUSTERED INDEX IX_Alerts_CameraId_RecordedAtUtc
    ON dbo.Alerts (CameraId, RecordedAtUtc DESC);
GO

/* ============================================================================
   3. APPEND-ONLY TRIGGER ON OccupancyEvents
   Guarantees historical occupancy records can never be overwritten or deleted.
   ============================================================================ */

IF OBJECT_ID(N'dbo.TR_OccupancyEvents_PreventModify', N'TR') IS NOT NULL
    DROP TRIGGER dbo.TR_OccupancyEvents_PreventModify;
GO

CREATE TRIGGER dbo.TR_OccupancyEvents_PreventModify
ON dbo.OccupancyEvents
INSTEAD OF UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    THROW 50001, 'OccupancyEvents is append-only. Historical occupancy records cannot be updated or deleted.', 1;
END;
GO

/* ============================================================================
   4. ANALYTICS & OPERATIONAL VIEWS
   ============================================================================ */

IF OBJECT_ID(N'dbo.vw_LiveSeatStatus', N'V') IS NOT NULL
    DROP VIEW dbo.vw_LiveSeatStatus;
GO

CREATE VIEW dbo.vw_LiveSeatStatus
AS
SELECT
    s.SeatId,
    s.Label,
    s.CurrentStatus,
    s.StatusChangedAtUtc,
    s.LastUpdatedUtc,
    DATEDIFF(SECOND, s.StatusChangedAtUtc, SYSUTCDATETIME()) AS SecondsInCurrentState,
    s.RectX,
    s.RectY,
    s.RectWidth,
    s.RectHeight,
    s.CameraId,
    c.Name         AS CameraName,
    c.Status       AS CameraStatus,
    sa.StudyAreaId,
    sa.AreaCode,
    sa.Name        AS StudyAreaName
FROM dbo.Seats AS s
INNER JOIN dbo.Cameras AS c
    ON s.CameraId = c.CameraId
INNER JOIN dbo.StudyAreas AS sa
    ON s.StudyAreaId = sa.StudyAreaId
WHERE s.IsActive = 1;
GO

IF OBJECT_ID(N'dbo.vw_HourlyOccupancySummary', N'V') IS NOT NULL
    DROP VIEW dbo.vw_HourlyOccupancySummary;
GO

CREATE VIEW dbo.vw_HourlyOccupancySummary
AS
SELECT
    sn.StudyAreaId,
    sa.AreaCode,
    sa.Name AS StudyAreaName,
    sn.CameraId,
    CAST(sn.RecordedAtUtc AS DATE)           AS UsageDateUtc,
    DATEPART(HOUR, sn.RecordedAtUtc)         AS HourOfDayUtc,
    COUNT(*)                                 AS SnapshotCount,
    AVG(CAST(sn.TotalSeats AS DECIMAL(10,2)))            AS AvgTotalSeats,
    AVG(CAST(sn.OccupiedCount AS DECIMAL(10,2)))         AS AvgOccupiedSeats,
    MAX(sn.OccupiedCount)                                AS PeakOccupiedSeats,
    MIN(sn.OccupiedCount)                                AS MinOccupiedSeats,
    AVG(CAST(sn.FreeCount AS DECIMAL(10,2)))             AS AvgFreeSeats,
    AVG(CAST(sn.ItemsLeftBehindCount AS DECIMAL(10,2)))  AS AvgItemsLeftBehind,
    AVG(
        CASE
            WHEN sn.TotalSeats > 0
                THEN (CAST(sn.OccupiedCount AS DECIMAL(10,4)) / sn.TotalSeats) * 100.0
            ELSE 0.0
        END
    ) AS AvgUtilizationPct
FROM dbo.OccupancySnapshots AS sn
INNER JOIN dbo.StudyAreas AS sa
    ON sn.StudyAreaId = sa.StudyAreaId
GROUP BY
    sn.StudyAreaId,
    sa.AreaCode,
    sa.Name,
    sn.CameraId,
    CAST(sn.RecordedAtUtc AS DATE),
    DATEPART(HOUR, sn.RecordedAtUtc);
GO

IF OBJECT_ID(N'dbo.vw_DailyUsageSummary', N'V') IS NOT NULL
    DROP VIEW dbo.vw_DailyUsageSummary;
GO

CREATE VIEW dbo.vw_DailyUsageSummary
AS
SELECT
    sn.StudyAreaId,
    sa.AreaCode,
    sa.Name AS StudyAreaName,
    CAST(sn.RecordedAtUtc AS DATE)                       AS UsageDateUtc,
    COUNT(*)                                             AS SnapshotCount,
    AVG(CAST(sn.OccupiedCount AS DECIMAL(10,2)))         AS AvgOccupiedSeats,
    MAX(sn.OccupiedCount)                                AS PeakOccupiedSeats,
    MIN(sn.OccupiedCount)                                AS MinOccupiedSeats,
    AVG(CAST(sn.FreeCount AS DECIMAL(10,2)))             AS AvgFreeSeats,
    AVG(
        CASE
            WHEN sn.TotalSeats > 0
                THEN (CAST(sn.OccupiedCount AS DECIMAL(10,4)) / sn.TotalSeats) * 100.0
            ELSE 0.0
        END
    ) AS AvgUtilizationPct
FROM dbo.OccupancySnapshots AS sn
INNER JOIN dbo.StudyAreas AS sa
    ON sn.StudyAreaId = sa.StudyAreaId
GROUP BY
    sn.StudyAreaId,
    sa.AreaCode,
    sa.Name,
    CAST(sn.RecordedAtUtc AS DATE);
GO

IF OBJECT_ID(N'dbo.vw_OpenAlertsTriage', N'V') IS NOT NULL
    DROP VIEW dbo.vw_OpenAlertsTriage;
GO

CREATE VIEW dbo.vw_OpenAlertsTriage
AS
SELECT
    a.AlertId,
    a.SeatId,
    s.Label        AS SeatLabel,
    a.CameraId,
    sa.StudyAreaId,
    sa.Name        AS StudyAreaName,
    a.AlertType,
    a.Severity,
    a.SeverityScore,
    a.Status,
    a.DetectedItemClass,
    a.Confidence,
    a.Description,
    a.RecordedAtUtc,
    DATEDIFF(MINUTE, a.RecordedAtUtc, SYSUTCDATETIME()) AS AgeMinutes
FROM dbo.Alerts AS a
INNER JOIN dbo.Seats AS s
    ON a.SeatId = s.SeatId
INNER JOIN dbo.StudyAreas AS sa
    ON s.StudyAreaId = sa.StudyAreaId
WHERE a.Status IN (N'Open', N'Acknowledged');
GO

/* ============================================================================
   5. STORED PROCEDURES
   ============================================================================ */

-- 5.1 Peak and Quiet Hours Analytics (supports FR10 & DSA top-k hour ranking)
IF OBJECT_ID(N'dbo.sp_GetPeakAndQuietHours', N'P') IS NOT NULL
    DROP PROCEDURE dbo.sp_GetPeakAndQuietHours;
GO

CREATE PROCEDURE dbo.sp_GetPeakAndQuietHours
    @StartDateUtc DATETIME2(3) = NULL,
    @EndDateUtc   DATETIME2(3) = NULL,
    @StudyAreaId  INT          = NULL,
    @TopK         INT          = 3
AS
BEGIN
    SET NOCOUNT ON;

    IF @TopK IS NULL OR @TopK < 1
        SET @TopK = 3;

    IF @EndDateUtc IS NULL
        SET @EndDateUtc = SYSUTCDATETIME();

    IF @StartDateUtc IS NULL
        SET @StartDateUtc = DATEADD(DAY, -7, @EndDateUtc);

    ;WITH HourlyAgg AS
    (
        SELECT
            DATEPART(HOUR, sn.RecordedAtUtc) AS HourOfDayUtc,
            COUNT(*)                         AS SampleCount,
            CAST(AVG(CAST(sn.OccupiedCount AS DECIMAL(10,2))) AS DECIMAL(10,2)) AS AvgOccupiedSeats,
            MAX(sn.OccupiedCount)            AS PeakOccupiedSeats,
            CAST(AVG(
                CASE
                    WHEN sn.TotalSeats > 0
                        THEN (CAST(sn.OccupiedCount AS DECIMAL(10,4)) / sn.TotalSeats) * 100.0
                    ELSE 0.0
                END
            ) AS DECIMAL(6,2)) AS AvgUtilizationPct
        FROM dbo.OccupancySnapshots AS sn
        WHERE sn.RecordedAtUtc >= @StartDateUtc
          AND sn.RecordedAtUtc <= @EndDateUtc
          AND (@StudyAreaId IS NULL OR sn.StudyAreaId = @StudyAreaId)
        GROUP BY DATEPART(HOUR, sn.RecordedAtUtc)
    )
    SELECT TOP (@TopK)
        N'Peak' AS PeriodType,
        HourOfDayUtc,
        SampleCount,
        AvgOccupiedSeats,
        PeakOccupiedSeats,
        AvgUtilizationPct
    FROM HourlyAgg
    ORDER BY AvgUtilizationPct DESC, AvgOccupiedSeats DESC, HourOfDayUtc ASC;

    ;WITH HourlyAgg AS
    (
        SELECT
            DATEPART(HOUR, sn.RecordedAtUtc) AS HourOfDayUtc,
            COUNT(*)                         AS SampleCount,
            CAST(AVG(CAST(sn.OccupiedCount AS DECIMAL(10,2))) AS DECIMAL(10,2)) AS AvgOccupiedSeats,
            MAX(sn.OccupiedCount)            AS PeakOccupiedSeats,
            CAST(AVG(
                CASE
                    WHEN sn.TotalSeats > 0
                        THEN (CAST(sn.OccupiedCount AS DECIMAL(10,4)) / sn.TotalSeats) * 100.0
                    ELSE 0.0
                END
            ) AS DECIMAL(6,2)) AS AvgUtilizationPct
        FROM dbo.OccupancySnapshots AS sn
        WHERE sn.RecordedAtUtc >= @StartDateUtc
          AND sn.RecordedAtUtc <= @EndDateUtc
          AND (@StudyAreaId IS NULL OR sn.StudyAreaId = @StudyAreaId)
        GROUP BY DATEPART(HOUR, sn.RecordedAtUtc)
    )
    SELECT TOP (@TopK)
        N'Quiet' AS PeriodType,
        HourOfDayUtc,
        SampleCount,
        AvgOccupiedSeats,
        PeakOccupiedSeats,
        AvgUtilizationPct
    FROM HourlyAgg
    ORDER BY AvgUtilizationPct ASC, AvgOccupiedSeats ASC, HourOfDayUtc ASC;
END;
GO

-- 5.2 Daily Usage Trend Analytics (supports FR10)
IF OBJECT_ID(N'dbo.sp_GetDailyUsageTrend', N'P') IS NOT NULL
    DROP PROCEDURE dbo.sp_GetDailyUsageTrend;
GO

CREATE PROCEDURE dbo.sp_GetDailyUsageTrend
    @Days        INT = 7,
    @StudyAreaId INT = NULL
AS
BEGIN
    SET NOCOUNT ON;

    IF @Days IS NULL OR @Days < 1
        SET @Days = 7;

    DECLARE @CutoffUtc DATETIME2(3) = DATEADD(DAY, -@Days, SYSUTCDATETIME());

    ;WITH DailySnapshots AS
    (
        SELECT
            CAST(sn.RecordedAtUtc AS DATE) AS UsageDateUtc,
            COUNT(*)                       AS SnapshotCount,
            CAST(AVG(CAST(sn.OccupiedCount AS DECIMAL(10,2))) AS DECIMAL(10,2)) AS AvgOccupiedSeats,
            MAX(sn.OccupiedCount)          AS PeakOccupiedSeats,
            CAST(AVG(CAST(sn.FreeCount AS DECIMAL(10,2))) AS DECIMAL(10,2))     AS AvgFreeSeats,
            CAST(AVG(
                CASE
                    WHEN sn.TotalSeats > 0
                        THEN (CAST(sn.OccupiedCount AS DECIMAL(10,4)) / sn.TotalSeats) * 100.0
                    ELSE 0.0
                END
            ) AS DECIMAL(6,2)) AS AvgUtilizationPct
        FROM dbo.OccupancySnapshots AS sn
        WHERE sn.RecordedAtUtc >= @CutoffUtc
          AND (@StudyAreaId IS NULL OR sn.StudyAreaId = @StudyAreaId)
        GROUP BY CAST(sn.RecordedAtUtc AS DATE)
    ),
    DailyTransitions AS
    (
        SELECT
            CAST(oe.RecordedAtUtc AS DATE) AS UsageDateUtc,
            SUM(CASE WHEN oe.NewStatus = N'Occupied' THEN 1 ELSE 0 END) AS OccupiedSessionsCount,
            COUNT(*) AS TotalTransitionsCount
        FROM dbo.OccupancyEvents AS oe
        INNER JOIN dbo.Seats AS s
            ON oe.SeatId = s.SeatId
        WHERE oe.RecordedAtUtc >= @CutoffUtc
          AND (@StudyAreaId IS NULL OR s.StudyAreaId = @StudyAreaId)
        GROUP BY CAST(oe.RecordedAtUtc AS DATE)
    ),
    DailyAlerts AS
    (
        SELECT
            CAST(a.RecordedAtUtc AS DATE) AS UsageDateUtc,
            COUNT(*) AS AlertCount
        FROM dbo.Alerts AS a
        INNER JOIN dbo.Seats AS s
            ON a.SeatId = s.SeatId
        WHERE a.RecordedAtUtc >= @CutoffUtc
          AND (@StudyAreaId IS NULL OR s.StudyAreaId = @StudyAreaId)
        GROUP BY CAST(a.RecordedAtUtc AS DATE)
    )
    SELECT
        ds.UsageDateUtc,
        ds.SnapshotCount,
        ds.AvgOccupiedSeats,
        ds.PeakOccupiedSeats,
        ds.AvgFreeSeats,
        ds.AvgUtilizationPct,
        ISNULL(dt.OccupiedSessionsCount, 0) AS OccupiedSessionsCount,
        ISNULL(dt.TotalTransitionsCount, 0) AS TotalTransitionsCount,
        ISNULL(da.AlertCount, 0)            AS AlertCount
    FROM DailySnapshots AS ds
    LEFT JOIN DailyTransitions AS dt
        ON ds.UsageDateUtc = dt.UsageDateUtc
    LEFT JOIN DailyAlerts AS da
        ON ds.UsageDateUtc = da.UsageDateUtc
    ORDER BY ds.UsageDateUtc ASC;
END;
GO

-- 5.3 Record Confirmed Seat State Transition (atomic update + append-only event)
IF OBJECT_ID(N'dbo.sp_RecordSeatTransition', N'P') IS NOT NULL
    DROP PROCEDURE dbo.sp_RecordSeatTransition;
GO

CREATE PROCEDURE dbo.sp_RecordSeatTransition
    @SeatId        NVARCHAR(32),
    @CameraId      NVARCHAR(32),
    @NewStatus     NVARCHAR(32),
    @Confidence    DECIMAL(4,3)  = NULL,
    @FrameNumber   BIGINT        = NULL,
    @Reason        NVARCHAR(200) = NULL,
    @RecordedAtUtc DATETIME2(3)  = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @RecordedAtUtc IS NULL
        SET @RecordedAtUtc = SYSUTCDATETIME();

    DECLARE @CurrentStatus NVARCHAR(32);

    BEGIN TRANSACTION;

    SELECT @CurrentStatus = s.CurrentStatus
    FROM dbo.Seats AS s WITH (UPDLOCK, HOLDLOCK)
    WHERE s.SeatId = @SeatId
      AND s.CameraId = @CameraId;

    IF @CurrentStatus IS NULL
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 50002, 'Seat or Camera mapping was not found.', 1;
    END;

    IF @CurrentStatus <> @NewStatus
    BEGIN
        INSERT INTO dbo.OccupancyEvents
        (
            SeatId,
            CameraId,
            PreviousStatus,
            NewStatus,
            Confidence,
            FrameNumber,
            Reason,
            RecordedAtUtc
        )
        VALUES
        (
            @SeatId,
            @CameraId,
            @CurrentStatus,
            @NewStatus,
            @Confidence,
            @FrameNumber,
            @Reason,
            @RecordedAtUtc
        );

        UPDATE dbo.Seats
        SET CurrentStatus      = @NewStatus,
            StatusChangedAtUtc = @RecordedAtUtc,
            LastUpdatedUtc     = @RecordedAtUtc
        WHERE SeatId = @SeatId;
    END
    ELSE
    BEGIN
        UPDATE dbo.Seats
        SET LastUpdatedUtc = @RecordedAtUtc
        WHERE SeatId = @SeatId;
    END;

    COMMIT TRANSACTION;
END;
GO

-- 5.4 Staff Verification / Dismissal of Alerts (supports FR11)
IF OBJECT_ID(N'dbo.sp_VerifyOrDismissAlert', N'P') IS NOT NULL
    DROP PROCEDURE dbo.sp_VerifyOrDismissAlert;
GO

CREATE PROCEDURE dbo.sp_VerifyOrDismissAlert
    @AlertId         BIGINT,
    @NewStatus       NVARCHAR(20),
    @VerifiedBy      NVARCHAR(100),
    @ResolutionNotes NVARCHAR(300) = NULL
AS
BEGIN
    SET NOCOUNT ON;

    IF @NewStatus NOT IN (N'Acknowledged', N'Verified', N'Dismissed', N'Resolved')
    BEGIN;
        THROW 50003, 'Invalid alert target status. Allowed: Acknowledged, Verified, Dismissed, Resolved.', 1;
    END;

    IF NULLIF(LTRIM(RTRIM(@VerifiedBy)), N'') IS NULL
    BEGIN;
        THROW 50004, 'VerifiedBy staff identifier is required.', 1;
    END;

    UPDATE dbo.Alerts
    SET Status          = @NewStatus,
        VerifiedBy      = @VerifiedBy,
        VerifiedAtUtc   = SYSUTCDATETIME(),
        ResolutionNotes = @ResolutionNotes
    WHERE AlertId = @AlertId;

    IF @@ROWCOUNT = 0
    BEGIN;
        THROW 50005, 'AlertId was not found.', 1;
    END;
END;
GO

PRINT 'GridEyeDb schema created/verified successfully.';
GO
