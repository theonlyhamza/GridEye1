using GridEye.Core.Enums;
using GridEye.Core.Models;

namespace GridEye.Core.Seats;

/// <summary>
/// Manages calibrated seats with O(1) dictionary/hashset lookup by SeatId
/// and O(1) maintained live occupancy counters.
/// </summary>
public class SeatManager
{
    private readonly object _sync = new();
    private readonly Dictionary<string, Seat> _seats = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _seatIds = new(StringComparer.OrdinalIgnoreCase);

    private int _freeCount;
    private int _occupiedCount;
    private int _itemsLeftBehindCount;
    private int _unknownCount;

    public int TotalCount
    {
        get { lock (_sync) { return _seats.Count; } }
    }

    /// <summary>
    /// Registers a seat by ID with an initial <see cref="SeatStatus.Unknown"/> state in O(1) average time.
    /// </summary>
    public bool AddSeat(string seatId, string cameraId = "CAM01")
    {
        if (string.IsNullOrWhiteSpace(seatId))
            throw new ArgumentException("Seat ID is required.", nameof(seatId));

        return AddSeat(new Seat
        {
            SeatId = seatId,
            CameraId = cameraId,
            Label = seatId,
            CurrentStatus = SeatStatus.Unknown
        });
    }

    /// <summary>
    /// Registers a full calibrated seat model in O(1) average time, updating maintained counters.
    /// </summary>
    public bool AddSeat(Seat seat)
    {
        ArgumentNullException.ThrowIfNull(seat);
        if (string.IsNullOrWhiteSpace(seat.SeatId))
            throw new ArgumentException("Seat ID is required.", nameof(seat));

        lock (_sync)
        {
            if (!_seatIds.Add(seat.SeatId))
                return false;

            _seats[seat.SeatId] = seat;
            AdjustCounter(seat.CurrentStatus, +1);
            return true;
        }
    }

    /// <summary>
    /// Checks whether a seat ID is registered in O(1) average time.
    /// </summary>
    public bool ContainsSeat(string seatId)
    {
        if (string.IsNullOrWhiteSpace(seatId)) return false;
        lock (_sync) { return _seatIds.Contains(seatId); }
    }

    /// <summary>
    /// Attempts to look up a seat by ID in O(1) average time.
    /// </summary>
    public bool TryGetSeat(string seatId, out Seat? seat)
    {
        if (string.IsNullOrWhiteSpace(seatId))
        {
            seat = null;
            return false;
        }

        lock (_sync)
        {
            return _seats.TryGetValue(seatId, out seat);
        }
    }

    /// <summary>
    /// Updates a seat's status in O(1) average time and keeps live counters synchronized.
    /// </summary>
    public bool UpdateStatus(string seatId, SeatStatus newStatus, DateTimeOffset? timestampUtc = null)
    {
        if (string.IsNullOrWhiteSpace(seatId))
            return false;

        lock (_sync)
        {
            if (!_seats.TryGetValue(seatId, out var seat))
                return false;

            var now = timestampUtc ?? DateTimeOffset.UtcNow;
            var oldStatus = seat.CurrentStatus;
            if (oldStatus != newStatus)
            {
                AdjustCounter(oldStatus, -1);
                AdjustCounter(newStatus, +1);
                seat.CurrentStatus = newStatus;
                seat.StatusChangedAtUtc = now;
            }

            seat.LastUpdatedUtc = now;
            return true;
        }
    }

    /// <summary>
    /// Removes a seat in O(1) average time and adjusts live counters.
    /// </summary>
    public bool RemoveSeat(string seatId)
    {
        if (string.IsNullOrWhiteSpace(seatId))
            return false;

        lock (_sync)
        {
            if (!_seats.Remove(seatId, out var removed))
                return false;

            _seatIds.Remove(seatId);
            AdjustCounter(removed.CurrentStatus, -1);
            return true;
        }
    }

    /// <summary>
    /// Reads the live count for a specific <see cref="SeatStatus"/> in O(1) time.
    /// </summary>
    public int CountByStatus(SeatStatus status)
    {
        lock (_sync)
        {
            return status switch
            {
                SeatStatus.Free => _freeCount,
                SeatStatus.Occupied => _occupiedCount,
                SeatStatus.ItemsLeftBehind => _itemsLeftBehindCount,
                SeatStatus.Unknown => _unknownCount,
                _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported seat status.")
            };
        }
    }

    /// <summary>
    /// Returns a consistent O(1) snapshot of all maintained status counters.
    /// </summary>
    public SeatCounts GetCounts()
    {
        lock (_sync)
        {
            return new SeatCounts(
                _seats.Count,
                _occupiedCount,
                _freeCount,
                _itemsLeftBehindCount,
                _unknownCount);
        }
    }

    public IReadOnlyDictionary<string, SeatStatus> GetAllSeats()
    {
        lock (_sync)
        {
            return _seats.ToDictionary(
                kvp => kvp.Key,
                kvp => kvp.Value.CurrentStatus,
                StringComparer.OrdinalIgnoreCase);
        }
    }

    public IReadOnlyList<Seat> GetSeatsByCamera(string cameraId)
    {
        if (string.IsNullOrWhiteSpace(cameraId))
            return Array.Empty<Seat>();

        lock (_sync)
        {
            return _seats.Values
                .Where(s => string.Equals(s.CameraId, cameraId, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
    }

    private void AdjustCounter(SeatStatus status, int delta)
    {
        switch (status)
        {
            case SeatStatus.Free:
                _freeCount += delta;
                break;
            case SeatStatus.Occupied:
                _occupiedCount += delta;
                break;
            case SeatStatus.ItemsLeftBehind:
                _itemsLeftBehindCount += delta;
                break;
            case SeatStatus.Unknown:
                _unknownCount += delta;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported seat status.");
        }
    }
}
