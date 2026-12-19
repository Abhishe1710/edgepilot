namespace EdgePilot.Core;

/// <summary>Collects latency samples and reports percentiles (linear interpolation).</summary>
public sealed class LatencyTracker
{
    private readonly List<double> _samples = new();
    private readonly object _gate = new();

    public void Record(double milliseconds)
    {
        if (double.IsNaN(milliseconds) || milliseconds < 0) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        lock (_gate) _samples.Add(milliseconds);
    }

    public int Count { get { lock (_gate) return _samples.Count; } }

    public double Percentile(double p)
    {
        if (p is < 0 or > 100) throw new ArgumentOutOfRangeException(nameof(p));
        double[] sorted;
        lock (_gate) sorted = _samples.OrderBy(x => x).ToArray();
        if (sorted.Length == 0) throw new InvalidOperationException("No samples recorded.");
        double rank = p / 100 * (sorted.Length - 1);
        int lo = (int)Math.Floor(rank), hi = (int)Math.Ceiling(rank);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (rank - lo);
    }

    public LatencySummary Summary() =>
        new(Count, Percentile(50), Percentile(95), Percentile(99), Percentile(100));
}

public sealed record LatencySummary(int Count, double P50Ms, double P95Ms, double P99Ms, double MaxMs);
