namespace Cdwm.Core.Tiling;

// A group's length is the sum of its sizes; rounding residue always lands on one child so the sum stays exact.
public static class SizeVector
{
    public static List<int> Even(int length, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        var share = length / count;
        var sizes = Enumerable.Repeat(share, count).ToList();
        sizes[^1] += length - share * count;
        return sizes;
    }

    // The new child gets an equal share; the others keep their proportions inside the remainder.
    public static void AddAt(List<int> sizes, int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, sizes.Count);
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        var length = sizes.Sum();
        var share = length / (sizes.Count + 1);
        var remainder = length - share;
        if (length > 0)
        {
            for (var i = 0; i < sizes.Count; i++)
                sizes[i] = Round((double)sizes[i] / length * remainder);
        }

        sizes.Insert(index, length - sizes.Sum());
    }

    // The freed length goes to the others in proportion to their sizes.
    public static void RemoveAt(List<int> sizes, int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, sizes.Count);
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        var length = sizes.Sum();
        var freed = sizes[index];
        sizes.RemoveAt(index);
        if (sizes.Count == 0)
            return;

        var remaining = length - freed;
        if (remaining <= 0)
        {
            Replace(sizes, Even(length, sizes.Count));
            return;
        }

        for (var i = 0; i < sizes.Count; i++)
            sizes[i] += Round((double)sizes[i] / remaining * freed);
        sizes[^1] += length - sizes.Sum();
    }

    public static void Rescale(List<int> sizes, int newLength)
    {
        if (sizes.Count == 0)
            return;

        var oldLength = sizes.Sum();
        if (oldLength == newLength)
            return;
        if (oldLength <= 0)
        {
            Replace(sizes, Even(newLength, sizes.Count));
            return;
        }

        for (var i = 0; i < sizes.Count; i++)
            sizes[i] = Round((double)sizes[i] / oldLength * newLength);
        sizes[^1] += newLength - sizes.Sum();
    }

    private static void Replace(List<int> sizes, List<int> values)
    {
        sizes.Clear();
        sizes.AddRange(values);
    }

    // Half away from zero, like Rust's f64::round.
    private static int Round(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}
