using GridEye.Api.DTOs;

namespace GridEye.Api.Services;

public class CameraSnapshotStore
{
    private readonly object _lock = new();

    private readonly Dictionary<string, CameraFrameDto> _byCamera = new(StringComparer.OrdinalIgnoreCase);
    private CameraFrameDto? _latestFrame;

    public void Update(CameraFrameDto frame)
    {
        lock (_lock)
        {
            // Concurrent requests can resume out of order after the coordinator releases its gate.
            if (_byCamera.TryGetValue(frame.CameraId, out var latest) &&
                (frame.Timestamp, frame.FrameNumber).CompareTo((latest.Timestamp, latest.FrameNumber)) <= 0)
                return;

            _byCamera[frame.CameraId] = frame;
            _latestFrame = frame;
        }
    }

    public CameraFrameDto? GetLatest(string? cameraId = null)
    {
        lock (_lock)
        {
            return string.IsNullOrWhiteSpace(cameraId) ? _latestFrame : _byCamera.GetValueOrDefault(cameraId);
        }
    }
}
