namespace FamilyFinance.Ui.Controls;

/// <summary>A value axis from zero with round steps (1, 2 or 5 times a power of ten), so its labels are easy to read.</summary>
public sealed record AxisScale(double Step, int Steps)
{
    private const int MaxSteps = 5;
    private static readonly double[] RoundSteps = [1, 2, 5, 10];

    public double Top => Step * Steps;

    /// <summary>The labelled values, from zero to <see cref="Top"/>.</summary>
    public IEnumerable<double> Ticks => Enumerable.Range(0, Steps + 1).Select(i => i * Step);

    /// <summary>The smallest scale that holds <paramref name="max"/>; never finer than whole units.</summary>
    public static AxisScale For(double max)
    {
        var atLeast = Math.Max(max / MaxSteps, 1);
        var power = Math.Pow(10, Math.Floor(Math.Log10(atLeast)));
        var step = RoundSteps.Select(m => m * power).First(s => s >= atLeast);
        return new AxisScale(step, Math.Max((int)Math.Ceiling(max / step), 1));
    }
}
