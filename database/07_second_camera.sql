/* Second camera (CAM02) in the Conference Room. Safe to run more than once.
   Seats for CAM02 are added by: python tools/calibrate_seats.py --camera 2 --push */
USE [GridEyeDb];
GO
IF NOT EXISTS (SELECT 1 FROM dbo.StudyAreas WHERE AreaCode = N'CONF_ROOM')
    INSERT INTO dbo.StudyAreas (AreaCode, Name, Floor, Capacity, IsActive)
    VALUES (N'CONF_ROOM', N'Conference Room', N'Ground Floor', 10, 1);

DECLARE @ConfId INT = (SELECT StudyAreaId FROM dbo.StudyAreas WHERE AreaCode = N'CONF_ROOM');

IF NOT EXISTS (SELECT 1 FROM dbo.Cameras WHERE CameraId = N'CAM02')
    INSERT INTO dbo.Cameras (CameraId, StudyAreaId, Name, LocationDescription, FrameWidth, FrameHeight, Status)
    VALUES (N'CAM02', @ConfId, N'Conference Room Camera', N'Camera covering the conference room seats', 640, 480, N'Offline');
ELSE
    UPDATE dbo.Cameras SET StudyAreaId = @ConfId WHERE CameraId = N'CAM02';

UPDATE dbo.Seats SET StudyAreaId = @ConfId WHERE CameraId = N'CAM02';
GO
