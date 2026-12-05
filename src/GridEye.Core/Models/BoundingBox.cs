namespace GridEye.Core.Models;

/// <summary>
/// Axis-aligned rectangle in original camera frame pixel coordinates.
/// </summary>
public sealed record BoundingBox
{
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }

    public int Right => X + Width;
    public int Bottom => Y + Height;
    public long Area => Width > 0 && Height > 0 ? (long)Width * Height : 0;

    public BoundingBox() { }

    public BoundingBox(int x, int y, int width, int height)
    {
        if (x < 0) throw new ArgumentOutOfRangeException(nameof(x), "X coordinate cannot be negative.");
        if (y < 0) throw new ArgumentOutOfRangeException(nameof(y), "Y coordinate cannot be negative.");
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Width must be positive.");
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "Height must be positive.");

        X = x;
        Y = y;
        Width = width;
        Height = height;
    }

    /// <summary>
    /// Computes the intersection area in square pixels with another bounding box.
    /// </summary>
    public long IntersectionArea(BoundingBox other)
    {
        ArgumentNullException.ThrowIfNull(other);

        int overlapLeft = Math.Max(X, other.X);
        int overlapTop = Math.Max(Y, other.Y);
        int overlapRight = Math.Min(Right, other.Right);
        int overlapBottom = Math.Min(Bottom, other.Bottom);

        if (overlapRight <= overlapLeft || overlapBottom <= overlapTop)
            return 0;

        return (long)(overlapRight - overlapLeft) * (overlapBottom - overlapTop);
    }

    /// <summary>
    /// Returns the fraction of <paramref name="other"/>'s area covered by this box (0.0 to 1.0).
    /// </summary>
    public double OverlapRatioOver(BoundingBox other)
    {
        ArgumentNullException.ThrowIfNull(other);
        long otherArea = other.Area;
        if (otherArea <= 0) return 0.0;
        return (double)IntersectionArea(other) / otherArea;
    }

    /// <summary>
    /// Returns the lower half of this bounding box, useful for person-to-seat association.
    /// </summary>
    public BoundingBox GetLowerBodyRegion()
    {
        int halfHeight = Math.Max(1, Height / 2);
        int lowerY = Y + (Height - halfHeight);
        return new BoundingBox(X, lowerY, Width, halfHeight);
    }
}
