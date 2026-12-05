namespace GridEye.Core.Seats;

/// <summary>
/// Immutable O(1) snapshot of seat status counts maintained by <see cref="SeatManager"/>.
/// </summary>
public readonly record struct SeatCounts(
    int Total,
    int Occupied,
    int Free,
    int ItemsLeftBehind,
    int Unknown);
