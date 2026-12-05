/* ============================================================================
   GridEye: Camera-Based Library Seat Monitoring System
   Script:  02_seed.sql
   Purpose: Idempotent baseline seed data: default Study Area, Camera (CAM01),
            and calibrated Seats (A1 through A6) for a 640x480 frame.
   Target:  Microsoft SQL Server (SSMS / sqlcmd)
   ============================================================================ */

SET NOCOUNT ON;
GO

USE [GridEyeDb];
GO

DECLARE @StudyAreaId INT;

/* ----------------------------------------------------------------------------
   1. Default Study Area
   ---------------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM dbo.StudyAreas WHERE AreaCode = N'MAIN_HALL')
BEGIN
    INSERT INTO dbo.StudyAreas (AreaCode, Name, Floor, Capacity, IsActive)
    VALUES (N'MAIN_HALL', N'Main Reading Hall', N'Ground Floor', 6, 1);
END;

SELECT @StudyAreaId = StudyAreaId
FROM dbo.StudyAreas
WHERE AreaCode = N'MAIN_HALL';

/* ----------------------------------------------------------------------------
   2. Default Camera (CAM01)
   ---------------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM dbo.Cameras WHERE CameraId = N'CAM01')
BEGIN
    INSERT INTO dbo.Cameras
    (
        CameraId,
        StudyAreaId,
        Name,
        LocationDescription,
        FrameWidth,
        FrameHeight,
        Status,
        LastHeartbeatUtc
    )
    VALUES
    (
        N'CAM01',
        @StudyAreaId,
        N'Main Hall Overview Camera',
        N'USB DroidCam mount covering Study Desks A1-A6 (640x480)',
        640,
        480,
        N'Offline',
        NULL
    );
END;

/* ----------------------------------------------------------------------------
   3. Calibrated Seats (A1 - A6)
   Bounding rectangles are defined in 640x480 frame coordinates alongside
   normalized [0..1] coordinates for resolution-independent matching.
   ---------------------------------------------------------------------------- */
DECLARE @SeedSeats TABLE
(
    SeatId      NVARCHAR(32) NOT NULL,
    Label       NVARCHAR(50) NOT NULL,
    RectX       INT          NOT NULL,
    RectY       INT          NOT NULL,
    RectWidth   INT          NOT NULL,
    RectHeight  INT          NOT NULL,
    NormX       DECIMAL(6,5) NOT NULL,
    NormY       DECIMAL(6,5) NOT NULL,
    NormWidth   DECIMAL(6,5) NOT NULL,
    NormHeight  DECIMAL(6,5) NOT NULL
);

INSERT INTO @SeedSeats
(
    SeatId, Label, RectX, RectY, RectWidth, RectHeight,
    NormX, NormY, NormWidth, NormHeight
)
VALUES
    (N'A1', N'Desk A1',  40,  70, 160, 160, 0.06250, 0.14583, 0.25000, 0.33333),
    (N'A2', N'Desk A2', 240,  70, 160, 160, 0.37500, 0.14583, 0.25000, 0.33333),
    (N'A3', N'Desk A3', 440,  70, 160, 160, 0.68750, 0.14583, 0.25000, 0.33333),
    (N'A4', N'Desk A4',  40, 260, 160, 160, 0.06250, 0.54167, 0.25000, 0.33333),
    (N'A5', N'Desk A5', 240, 260, 160, 160, 0.37500, 0.54167, 0.25000, 0.33333),
    (N'A6', N'Desk A6', 440, 260, 160, 160, 0.68750, 0.54167, 0.25000, 0.33333);

INSERT INTO dbo.Seats
(
    SeatId,
    StudyAreaId,
    CameraId,
    Label,
    RectX,
    RectY,
    RectWidth,
    RectHeight,
    NormX,
    NormY,
    NormWidth,
    NormHeight,
    CurrentStatus,
    IsActive
)
SELECT
    s.SeatId,
    @StudyAreaId,
    N'CAM01',
    s.Label,
    s.RectX,
    s.RectY,
    s.RectWidth,
    s.RectHeight,
    s.NormX,
    s.NormY,
    s.NormWidth,
    s.NormHeight,
    N'Unknown',
    1
FROM @SeedSeats AS s
WHERE NOT EXISTS
(
    SELECT 1
    FROM dbo.Seats AS existing
    WHERE existing.SeatId = s.SeatId
);

PRINT 'GridEyeDb baseline seed completed (StudyAreas: MAIN_HALL, Camera: CAM01, Seats: A1-A6).';
GO
