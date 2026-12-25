namespace IncidentCopilot.Core.Evaluation;

public sealed record Interval(double Lower, double Upper);

public static class ConfidenceInterval
{
    public static Interval Wilson(int successes, int total, double z = 1.96)
    {
        if (total <= 0)
        {
            return new Interval(0.0, 0.0);
        }

        ArgumentOutOfRangeException.ThrowIfNegative(successes);
        if (successes > total)
        {
            throw new ArgumentOutOfRangeException(nameof(successes), "Successes cannot exceed total.");
        }

        var n = (double)total;
        var p = successes / n;
        var z2 = z * z;
        var denom = 1.0 + z2 / n;
        var center = (p + z2 / (2.0 * n)) / denom;
        var margin = (z / denom) * Math.Sqrt((p * (1.0 - p) + z2 / (4.0 * n)) / n);

        return new Interval(
            Lower: Math.Clamp(center - margin, 0.0, 1.0),
            Upper: Math.Clamp(center + margin, 0.0, 1.0));
    }
}
