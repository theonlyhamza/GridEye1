using GridEye.Api.DTOs;

namespace GridEye.Api.Services;

public class CameraSnapshotStore
{
    private readonly object _lock = new();

    private CameraFrameDto? _latestFrame;

    public void Update(CameraFrameDto frame)
    {
        lock (_lock)
        {
            _latestFrame = frame;
        }
    }

    public CameraFrameDto? GetLatest()
    {
        lock (_lock)
        {
            return _latestFrame;
        }
    }
}