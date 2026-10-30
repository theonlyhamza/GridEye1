
namespace GridEye.Core.Seats;

public class SeatManager
{
    private readonly Dictionary<string, SeatStatus> _seats = new();

    public void AddSeat(string seatId)
    {
        if (string.IsNullOrWhiteSpace(seatId))
            throw new ArgumentException("Seat ID is required.");

        _seats.TryAdd(seatId, SeatStatus.Unknown);
    }

    public bool UpdateStatus(string seatId, SeatStatus status)
    {
        if (!_seats.ContainsKey(seatId))
            return false;

        _seats[seatId] = status;
        return true;
    }

    public int CountByStatus(SeatStatus status)
    {
        return _seats.Values.Count(s => s == status);
    }

    public IReadOnlyDictionary<string, SeatStatus> GetAllSeats()
    {
        return _seats;
    }
}
