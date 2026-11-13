namespace Uicheck.Core.Shots;

// The five row filters of the PNG standard, undone in place: None, Sub, Up, Average and
// Paeth. The bytes per pixel are 3 (RGB) or 4 (RGBA).
internal static class PngFilter
{
    // Undoes the filter of one row; false for a filter byte the standard does not know.
    internal static bool Undo(byte filter, Span<byte> current, ReadOnlySpan<byte> previous, int bpp)
    {
        if (filter > 4)
        {
            return false;
        }

        if (filter is 1)
        {
            Sub(current, bpp);
        }
        else if (filter is 2)
        {
            Up(current, previous);
        }
        else if (filter is 3)
        {
            Average(current, previous, bpp);
        }
        else if (filter is 4)
        {
            Paeth(current, previous, bpp);
        }

        return true;
    }

    // Sub: each byte adds the byte of the pixel to its left.
    private static void Sub(Span<byte> current, int bpp)
    {
        for (int i = bpp; i < current.Length; i++)
        {
            current[i] = (byte)(current[i] + current[i - bpp]);
        }
    }

    // Up: each byte adds the byte above it.
    private static void Up(Span<byte> current, ReadOnlySpan<byte> previous)
    {
        for (int i = 0; i < current.Length; i++)
        {
            current[i] = (byte)(current[i] + previous[i]);
        }
    }

    // Average: each byte adds the floor of the mean of the left and the upper byte.
    private static void Average(Span<byte> current, ReadOnlySpan<byte> previous, int bpp)
    {
        for (int i = 0; i < current.Length; i++)
        {
            int left = i >= bpp ? current[i - bpp] : 0;
            current[i] = (byte)(current[i] + ((left + previous[i]) >> 1));
        }
    }

    // Paeth: each byte adds the one of left, up and upper left that is nearest to
    // left + up - upper left.
    private static void Paeth(Span<byte> current, ReadOnlySpan<byte> previous, int bpp)
    {
        for (int i = 0; i < current.Length; i++)
        {
            int left = i >= bpp ? current[i - bpp] : 0;
            int upLeft = i >= bpp ? previous[i - bpp] : 0;
            current[i] = (byte)(current[i] + Predict(left, previous[i], upLeft));
        }
    }

    // The Paeth predictor of the PNG standard.
    private static int Predict(int left, int up, int upLeft)
    {
        int estimate = left + up - upLeft;
        int toLeft = Math.Abs(estimate - left);
        int toUp = Math.Abs(estimate - up);
        int toUpLeft = Math.Abs(estimate - upLeft);
        if (toLeft <= toUp && toLeft <= toUpLeft)
        {
            return left;
        }

        return toUp <= toUpLeft ? up : upLeft;
    }
}
