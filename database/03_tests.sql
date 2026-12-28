/* ============================================================================
   GridEye: Camera-Based Library Seat Monitoring System
   Script:  03_tests.sql
   Purpose: Automated SQL verification suite testing schema objects, seed data,
            foreign keys, CHECK constraints, append-only OccupancyEvents trigger,
            stored procedures, and analytics views.
            Prints PASS/FAIL for each test and raises an error if any test fails.
   Target:  Microsoft SQL Server (SSMS / sqlcmd)
   ============================================================================ */

SET NOCOUNT ON;
SET XACT_ABORT OFF;
GO

USE [GridEyeDb];
GO

DECLARE @PassedCount INT = 0;
DECLARE @FailedCount INT = 0;
DECLARE @StudyAreaId INT;
DECLARE @EvtId BIGINT;
DECLARE @AlertId BIGINT;

SELECT @StudyAreaId = StudyAreaId
FROM dbo.StudyAreas
WHERE AreaCode = N'MAIN_HALL';

PRINT '============================================================';
PRINT 'GridEyeDb Automated Database Verification Suite';
PRINT '============================================================';

/* ----------------------------------------------------------------------------
   TEST 1: Core tables, trigger, views, and stored procedures exist
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.StudyAreas', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.Cameras', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.Seats', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.OccupancyEvents', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.OccupancySnapshots', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.Alerts', N'U') IS NOT NULL
   AND OBJECT_ID(N'dbo.TR_OccupancyEvents_PreventModify', N'TR') IS NOT NULL
   AND OBJECT_ID(N'dbo.vw_LiveSeatStatus', N'V') IS NOT NULL
   AND OBJECT_ID(N'dbo.vw_HourlyOccupancySummary', N'V') IS NOT NULL
   AND OBJECT_ID(N'dbo.vw_DailyUsageSummary', N'V') IS NOT NULL
   AND OBJECT_ID(N'dbo.vw_OpenAlertsTriage', N'V') IS NOT NULL
   AND OBJECT_ID(N'dbo.sp_GetPeakAndQuietHours', N'P') IS NOT NULL
   AND OBJECT_ID(N'dbo.sp_GetDailyUsageTrend', N'P') IS NOT NULL
   AND OBJECT_ID(N'dbo.sp_RecordSeatTransition', N'P') IS NOT NULL
   AND OBJECT_ID(N'dbo.sp_VerifyOrDismissAlert', N'P') IS NOT NULL
BEGIN
    PRINT 'PASS [T01]: All required tables, trigger, views, and stored procedures exist.';
    SET @PassedCount += 1;
END
ELSE
BEGIN
    PRINT 'FAIL [T01]: One or more required database objects are missing.';
    SET @FailedCount += 1;
END;

/* ----------------------------------------------------------------------------
   TEST 2: Baseline seed data exists (MAIN_HALL, CAM01, A1-A6)
   ---------------------------------------------------------------------------- */
IF @StudyAreaId IS NOT NULL
   AND EXISTS (SELECT 1 FROM dbo.Cameras WHERE CameraId = N'CAM01')
   AND (SELECT COUNT(*) FROM dbo.Seats WHERE SeatId IN (N'A1', N'A2', N'A3', N'A4', N'A5', N'A6')) = 6
BEGIN
    PRINT 'PASS [T02]: Seeded StudyArea (MAIN_HALL), Camera (CAM01), and 6 Seats (A1-A6) found.';
    SET @PassedCount += 1;
END
ELSE
BEGIN
    PRINT 'FAIL [T02]: Baseline seed data missing. Run 02_seed.sql before 03_tests.sql.';
    SET @FailedCount += 1;
END;

/* ----------------------------------------------------------------------------
   TEST 3: Valid inserts into Seats, OccupancySnapshots, Alerts, OccupancyEvents
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.Seats
        (SeatId, StudyAreaId, CameraId, Label, RectX, RectY, RectWidth, RectHeight, CurrentStatus)
    VALUES
        (N'TEST_SEAT', @StudyAreaId, N'CAM01', N'Test Seat', 10, 10, 100, 100, N'Free');

    INSERT INTO dbo.OccupancySnapshots
        (CameraId, StudyAreaId, TotalSeats, OccupiedCount, FreeCount, ItemsLeftBehindCount, UnknownCount, PeopleDetected, BagsDetected)
    VALUES
        (N'CAM01', @StudyAreaId, 6, 2, 3, 1, 0, 2, 1);

    INSERT INTO dbo.Alerts
        (SeatId, CameraId, AlertType, Severity, SeverityScore, Status, Description, DetectedItemClass, Confidence)
    VALUES
        (N'TEST_SEAT', N'CAM01', N'PossibleUnattendedItem', N'High', 3, N'Open', N'Test unattended backpack alert', N'backpack', 0.910);

    INSERT INTO dbo.OccupancyEvents
        (SeatId, CameraId, PreviousStatus, NewStatus, Confidence, FrameNumber, Reason)
    VALUES
        (N'TEST_SEAT', N'CAM01', N'Unknown', N'Free', 0.950, 100, N'Initial test check');

    ROLLBACK TRANSACTION;
    PRINT 'PASS [T03]: Valid inserts succeeded across Seats, OccupancySnapshots, Alerts, and OccupancyEvents.';
    SET @PassedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    PRINT 'FAIL [T03]: Valid insert failed unexpectedly: ' + ERROR_MESSAGE();
    SET @FailedCount += 1;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 4: Foreign Key enforcement (Seats -> Cameras)
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.Seats
        (SeatId, StudyAreaId, CameraId, Label, RectX, RectY, RectWidth, RectHeight, CurrentStatus)
    VALUES
        (N'BAD_FK_SEAT', @StudyAreaId, N'CAM_NONEXISTENT', N'Bad Seat', 0, 0, 50, 50, N'Free');

    ROLLBACK TRANSACTION;
    PRINT 'FAIL [T04]: FK constraint FK_Seats_Cameras allowed nonexistent CameraId.';
    SET @FailedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() = 547
    BEGIN
        PRINT 'PASS [T04]: FK constraint rejected Seat insert with unknown CameraId.';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        PRINT 'FAIL [T04]: Expected FK error 547, got ' + CAST(ERROR_NUMBER() AS NVARCHAR(10)) + ': ' + ERROR_MESSAGE();
        SET @FailedCount += 1;
    END;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 5: Foreign Key enforcement (OccupancyEvents -> Seats)
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.OccupancyEvents
        (SeatId, CameraId, PreviousStatus, NewStatus)
    VALUES
        (N'SEAT_DOES_NOT_EXIST', N'CAM01', N'Free', N'Occupied');

    ROLLBACK TRANSACTION;
    PRINT 'FAIL [T05]: FK constraint FK_OccupancyEvents_Seats allowed unknown SeatId.';
    SET @FailedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() = 547
    BEGIN
        PRINT 'PASS [T05]: FK constraint rejected OccupancyEvents insert with unknown SeatId.';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        PRINT 'FAIL [T05]: Expected FK error 547, got ' + CAST(ERROR_NUMBER() AS NVARCHAR(10)) + ': ' + ERROR_MESSAGE();
        SET @FailedCount += 1;
    END;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 6: CHECK constraint on Seats.CurrentStatus
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.Seats
        (SeatId, StudyAreaId, CameraId, Label, RectX, RectY, RectWidth, RectHeight, CurrentStatus)
    VALUES
        (N'BAD_STATUS_SEAT', @StudyAreaId, N'CAM01', N'Invalid Status', 0, 0, 50, 50, N'Studying');

    ROLLBACK TRANSACTION;
    PRINT 'FAIL [T06]: CHECK constraint allowed invalid Seat CurrentStatus.';
    SET @FailedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() = 547
    BEGIN
        PRINT 'PASS [T06]: CHECK constraint rejected invalid Seat CurrentStatus (e.g. Studying).';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        PRINT 'FAIL [T06]: Unexpected error on invalid Seat status: ' + ERROR_MESSAGE();
        SET @FailedCount += 1;
    END;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 7: CHECK constraint on Seats bounding rectangle dimensions
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.Seats
        (SeatId, StudyAreaId, CameraId, Label, RectX, RectY, RectWidth, RectHeight, CurrentStatus)
    VALUES
        (N'BAD_RECT_SEAT', @StudyAreaId, N'CAM01', N'Zero Width', 10, 10, 0, 100, N'Free');

    ROLLBACK TRANSACTION;
    PRINT 'FAIL [T07]: CHECK constraint allowed zero-width seat rectangle.';
    SET @FailedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() = 547
    BEGIN
        PRINT 'PASS [T07]: CHECK constraint rejected invalid seat bounding box (RectWidth <= 0).';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        PRINT 'FAIL [T07]: Unexpected error on invalid seat rectangle: ' + ERROR_MESSAGE();
        SET @FailedCount += 1;
    END;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 8: CHECK constraint on Alerts.Status and Alerts.Severity
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.Alerts
        (SeatId, CameraId, AlertType, Severity, SeverityScore, Status, Description)
    VALUES
        (N'A1', N'CAM01', N'PossibleUnattendedItem', N'Medium', 2, N'Ignored', N'Bad alert status');

    ROLLBACK TRANSACTION;
    PRINT 'FAIL [T08]: CHECK constraint allowed invalid Alert Status.';
    SET @FailedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() = 547
    BEGIN
        PRINT 'PASS [T08]: CHECK constraint rejected invalid Alert Status (e.g. Ignored).';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        PRINT 'FAIL [T08]: Unexpected error on invalid Alert Status: ' + ERROR_MESSAGE();
        SET @FailedCount += 1;
    END;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 9: CHECK constraint on OccupancySnapshots count sum
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.OccupancySnapshots
        (CameraId, StudyAreaId, TotalSeats, OccupiedCount, FreeCount, ItemsLeftBehindCount, UnknownCount)
    VALUES
        (N'CAM01', @StudyAreaId, 6, 4, 4, 0, 0);

    ROLLBACK TRANSACTION;
    PRINT 'FAIL [T09]: CHECK constraint allowed mismatched OccupancySnapshots seat totals.';
    SET @FailedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() = 547
    BEGIN
        PRINT 'PASS [T09]: CHECK constraint rejected OccupancySnapshots where seat counts did not sum to TotalSeats.';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        PRINT 'FAIL [T09]: Unexpected error on invalid snapshot counts: ' + ERROR_MESSAGE();
        SET @FailedCount += 1;
    END;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 10: CHECK constraint on OccupancyEvents state change (Previous <> New)
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.OccupancyEvents
        (SeatId, CameraId, PreviousStatus, NewStatus)
    VALUES
        (N'A1', N'CAM01', N'Occupied', N'Occupied');

    ROLLBACK TRANSACTION;
    PRINT 'FAIL [T10]: CHECK constraint allowed no-op OccupancyEvents transition (Occupied -> Occupied).';
    SET @FailedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() = 547
    BEGIN
        PRINT 'PASS [T10]: CHECK constraint rejected OccupancyEvents where PreviousStatus equals NewStatus.';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        PRINT 'FAIL [T10]: Unexpected error on same-state event: ' + ERROR_MESSAGE();
        SET @FailedCount += 1;
    END;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 11: Append-only trigger blocks UPDATE on OccupancyEvents
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.OccupancyEvents
        (SeatId, CameraId, PreviousStatus, NewStatus, Confidence, FrameNumber, Reason)
    VALUES
        (N'A1', N'CAM01', N'Free', N'Occupied', 0.940, 1, N'Trigger update test');

    SET @EvtId = SCOPE_IDENTITY();

    UPDATE dbo.OccupancyEvents
    SET NewStatus = N'Free'
    WHERE EventId = @EvtId;

    ROLLBACK TRANSACTION;
    PRINT 'FAIL [T11]: UPDATE on OccupancyEvents was NOT blocked by trigger.';
    SET @FailedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() = 50001
    BEGIN
        PRINT 'PASS [T11]: Trigger TR_OccupancyEvents_PreventModify blocked UPDATE on OccupancyEvents.';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        PRINT 'FAIL [T11]: Expected trigger error 50001, got ' + CAST(ERROR_NUMBER() AS NVARCHAR(10)) + ': ' + ERROR_MESSAGE();
        SET @FailedCount += 1;
    END;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 12: Append-only trigger blocks DELETE on OccupancyEvents
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.OccupancyEvents
        (SeatId, CameraId, PreviousStatus, NewStatus, Confidence, FrameNumber, Reason)
    VALUES
        (N'A1', N'CAM01', N'Free', N'Occupied', 0.940, 2, N'Trigger delete test');

    SET @EvtId = SCOPE_IDENTITY();

    DELETE FROM dbo.OccupancyEvents
    WHERE EventId = @EvtId;

    ROLLBACK TRANSACTION;
    PRINT 'FAIL [T12]: DELETE on OccupancyEvents was NOT blocked by trigger.';
    SET @FailedCount += 1;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    IF ERROR_NUMBER() = 50001
    BEGIN
        PRINT 'PASS [T12]: Trigger TR_OccupancyEvents_PreventModify blocked DELETE on OccupancyEvents.';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        PRINT 'FAIL [T12]: Expected trigger error 50001, got ' + CAST(ERROR_NUMBER() AS NVARCHAR(10)) + ': ' + ERROR_MESSAGE();
        SET @FailedCount += 1;
    END;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 13: Stored Procedure sp_RecordSeatTransition updates Seat & logs Event
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @OrigStatus NVARCHAR(32);
    DECLARE @TargetStatus NVARCHAR(32);
    SELECT @OrigStatus = CurrentStatus FROM dbo.Seats WHERE SeatId = N'A1';
    SET @TargetStatus = CASE WHEN @OrigStatus = N'Occupied' THEN N'Free' ELSE N'Occupied' END;

    EXEC dbo.sp_RecordSeatTransition
        @SeatId      = N'A1',
        @CameraId    = N'CAM01',
        @NewStatus   = @TargetStatus,
        @Confidence  = 0.925,
        @FrameNumber = 500,
        @Reason      = N'Automated test transition';

    IF EXISTS (SELECT 1 FROM dbo.Seats WHERE SeatId = N'A1' AND CurrentStatus = @TargetStatus)
       AND EXISTS (SELECT 1 FROM dbo.OccupancyEvents WHERE SeatId = N'A1' AND NewStatus = @TargetStatus AND FrameNumber = 500)
    BEGIN
        ROLLBACK TRANSACTION;
        PRINT 'PASS [T13]: sp_RecordSeatTransition atomically updated Seat and appended OccupancyEvent.';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        ROLLBACK TRANSACTION;
        PRINT 'FAIL [T13]: sp_RecordSeatTransition did not update Seat or append OccupancyEvent.';
        SET @FailedCount += 1;
    END;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    PRINT 'FAIL [T13]: sp_RecordSeatTransition threw an error: ' + ERROR_MESSAGE();
    SET @FailedCount += 1;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 14: Stored Procedure sp_VerifyOrDismissAlert updates verification fields
   ---------------------------------------------------------------------------- */
BEGIN TRY
    BEGIN TRANSACTION;

    INSERT INTO dbo.Alerts
        (SeatId, CameraId, AlertType, Severity, SeverityScore, Status, Description, DetectedItemClass, Confidence)
    VALUES
        (N'A2', N'CAM01', N'PossibleUnattendedItem', N'High', 3, N'Open', N'Test bag verification', N'backpack', 0.890);

    SET @AlertId = SCOPE_IDENTITY();

    EXEC dbo.sp_VerifyOrDismissAlert
        @AlertId         = @AlertId,
        @NewStatus       = N'Verified',
        @VerifiedBy      = N'librarian.staff1',
        @ResolutionNotes = N'Confirmed unattended bag at Desk A2.';

    IF EXISTS (
        SELECT 1
        FROM dbo.Alerts
        WHERE AlertId = @AlertId
          AND Status = N'Verified'
          AND VerifiedBy = N'librarian.staff1'
          AND VerifiedAtUtc IS NOT NULL
    )
    BEGIN
        ROLLBACK TRANSACTION;
        PRINT 'PASS [T14]: sp_VerifyOrDismissAlert recorded staff verification metadata.';
        SET @PassedCount += 1;
    END
    ELSE
    BEGIN
        ROLLBACK TRANSACTION;
        PRINT 'FAIL [T14]: sp_VerifyOrDismissAlert did not persist expected fields.';
        SET @FailedCount += 1;
    END;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    PRINT 'FAIL [T14]: sp_VerifyOrDismissAlert threw an error: ' + ERROR_MESSAGE();
    SET @FailedCount += 1;
END CATCH;

/* ----------------------------------------------------------------------------
   TEST 15: Analytics views and reporting stored procedures execute cleanly
   ---------------------------------------------------------------------------- */
BEGIN TRY
    DECLARE @ViewCount INT;
    SELECT @ViewCount = COUNT(*) FROM dbo.vw_LiveSeatStatus;
    SELECT @ViewCount = COUNT(*) FROM dbo.vw_HourlyOccupancySummary;
    SELECT @ViewCount = COUNT(*) FROM dbo.vw_DailyUsageSummary;
    SELECT @ViewCount = COUNT(*) FROM dbo.vw_OpenAlertsTriage;

    EXEC dbo.sp_GetPeakAndQuietHours @TopK = 3;
    EXEC dbo.sp_GetDailyUsageTrend @Days = 7;

    PRINT 'PASS [T15]: All analytics views and reporting stored procedures executed without error.';
    SET @PassedCount += 1;
END TRY
BEGIN CATCH
    PRINT 'FAIL [T15]: Analytics query failed: ' + ERROR_MESSAGE();
    SET @FailedCount += 1;
END CATCH;

/* ----------------------------------------------------------------------------
   SUMMARY
   ---------------------------------------------------------------------------- */
PRINT '============================================================';
PRINT 'Test Summary: ' + CAST(@PassedCount AS NVARCHAR(10)) + ' PASSED, '
      + CAST(@FailedCount AS NVARCHAR(10)) + ' FAILED.';
PRINT '============================================================';

IF @FailedCount > 0
BEGIN;
    THROW 50099, 'One or more GridEyeDb verification tests failed.', 1;
END;
GO
