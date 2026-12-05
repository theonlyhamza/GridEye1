using GridEye.Api.DTOs;
using GridEye.Core.Interfaces;
using GridEye.Core.Models;

namespace GridEye.Api.Services;

public sealed record FrameValidationResult(
    bool IsValid,
    int StatusCode,
    string? ErrorMessage,
    FrameObservation? Observation)
{
    public static FrameValidationResult Success(FrameObservation observation) =>
        new(true, StatusCodes.Status200OK, null, observation);

    public static FrameValidationResult Fail(int statusCode, string errorMessage) =>
        new(false, statusCode, errorMessage, null);
}

/// <summary>
/// Validates incoming Python ML JSON frames against schema, bounds, freshness, and registered camera/seat metadata.
/// </summary>
public sealed class FrameValidator
{
    private readonly TimeSpan _maxFrameAge;
    private readonly TimeSpan _maxFutureSkew;
    private readonly TimeProvider _timeProvider;

    public FrameValidator(IConfiguration configuration, TimeProvider? timeProvider = null)
    {
        int maxAgeSeconds = configuration.GetValue<int?>("Occupancy:MaxFrameAgeSeconds") ?? 300;
        int maxSkewSeconds = configuration.GetValue<int?>("Occupancy:MaxFutureSkewSeconds") ?? 60;
        _maxFrameAge = TimeSpan.FromSeconds(Math.Max(1, maxAgeSeconds));
        _maxFutureSkew = TimeSpan.FromSeconds(Math.Max(1, maxSkewSeconds));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<FrameValidationResult> ValidateAsync(
        CameraFrameDto? dto,
        IUnitOfWork unitOfWork,
        CancellationToken cancellationToken = default)
    {
        if (dto is null)
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Request body is required.");

        if (dto.SchemaVersion != 1)
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, $"Unsupported schemaVersion '{dto.SchemaVersion}'. Expected 1.");

        if (string.IsNullOrWhiteSpace(dto.CameraId))
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Camera ID is required.");

        if (dto.FrameNumber < 0)
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Frame number cannot be negative.");

        if (dto.FrameWidth <= 0 || dto.FrameHeight <= 0)
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Frame dimensions must be positive.");

        if (dto.Timestamp == default || dto.Timestamp.Offset != TimeSpan.Zero)
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Timestamp must be a valid UTC timestamp.");

        var nowUtc = _timeProvider.GetUtcNow();
        if (dto.Timestamp > nowUtc + _maxFutureSkew)
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Frame timestamp is too far in the future.");

        if (nowUtc - dto.Timestamp > _maxFrameAge)
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Frame timestamp is stale.");

        if (dto.People is null)
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "People list cannot be null.");

        if (dto.Objects is null)
            return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Objects list cannot be null.");

        var camera = await unitOfWork.Cameras.GetByIdAsync(dto.CameraId, cancellationToken);
        if (camera is null)
            return FrameValidationResult.Fail(StatusCodes.Status404NotFound, $"Unknown camera '{dto.CameraId}'.");

        var cameraSeats = await unitOfWork.Seats.GetByCameraIdAsync(dto.CameraId, cancellationToken);
        var validSeatIds = cameraSeats.Select(s => s.SeatId).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var people = new List<ObservedPerson>(dto.People.Count);
        foreach (var person in dto.People)
        {
            if (person is null)
                return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Person detection cannot be null.");

            if (person.TrackId.HasValue && person.TrackId.Value < 0)
                return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Tracking ID cannot be negative.");

            if (person.Confidence is < 0 or > 1 || double.IsNaN(person.Confidence))
                return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Invalid person confidence score.");

            if (!ValidateBoundingBox(person.BoundingBox, dto.FrameWidth, dto.FrameHeight, out var boxError, out var box))
                return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, boxError!);

            if (!string.IsNullOrWhiteSpace(person.SeatId) && !validSeatIds.Contains(person.SeatId))
                return FrameValidationResult.Fail(StatusCodes.Status404NotFound, $"Unknown seat '{person.SeatId}' for camera '{dto.CameraId}'.");

            people.Add(new ObservedPerson
            {
                TrackId = person.TrackId,
                Confidence = person.Confidence,
                SeatId = person.SeatId,
                BoundingBox = box
            });
        }

        var objects = new List<ObservedObject>(dto.Objects.Count);
        foreach (var obj in dto.Objects)
        {
            if (obj is null)
                return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Object detection cannot be null.");

            if (string.IsNullOrWhiteSpace(obj.ClassName))
                return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Object className is required.");

            if (obj.Confidence is < 0 or > 1 || double.IsNaN(obj.Confidence))
                return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, "Invalid object confidence score.");

            if (!ValidateBoundingBox(obj.BoundingBox, dto.FrameWidth, dto.FrameHeight, out var boxError, out var box))
                return FrameValidationResult.Fail(StatusCodes.Status400BadRequest, boxError!);

            if (!string.IsNullOrWhiteSpace(obj.SeatId) && !validSeatIds.Contains(obj.SeatId))
                return FrameValidationResult.Fail(StatusCodes.Status404NotFound, $"Unknown seat '{obj.SeatId}' for camera '{dto.CameraId}'.");

            objects.Add(new ObservedObject
            {
                ClassName = obj.ClassName.Trim(),
                Confidence = obj.Confidence,
                SeatId = obj.SeatId,
                BoundingBox = box
            });
        }

        var observation = new FrameObservation
        {
            SchemaVersion = dto.SchemaVersion,
            CameraId = dto.CameraId,
            TimestampUtc = dto.Timestamp,
            FrameNumber = dto.FrameNumber,
            FrameWidth = dto.FrameWidth,
            FrameHeight = dto.FrameHeight,
            People = people,
            Objects = objects
        };

        return FrameValidationResult.Success(observation);
    }

    private static bool ValidateBoundingBox(
        BoundingBoxDto? dto,
        int frameWidth,
        int frameHeight,
        out string? error,
        out BoundingBox? box)
    {
        box = null;
        if (dto is null)
        {
            error = "Bounding box is required.";
            return false;
        }

        if (dto.X < 0 || dto.Y < 0 || dto.Width <= 0 || dto.Height <= 0)
        {
            error = "Invalid bounding box coordinates or dimensions.";
            return false;
        }

        if (dto.X + dto.Width > frameWidth || dto.Y + dto.Height > frameHeight)
        {
            error = "Bounding box exceeds frame boundaries.";
            return false;
        }

        box = new BoundingBox(dto.X, dto.Y, dto.Width, dto.Height);
        error = null;
        return true;
    }
}
