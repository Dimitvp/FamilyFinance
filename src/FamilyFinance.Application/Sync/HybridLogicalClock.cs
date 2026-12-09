using System.Globalization;

namespace FamilyFinance.Application.Sync;

/// <summary>
/// A point on a hybrid logical clock: wall-clock milliseconds, a counter for events within the same millisecond
/// (or when the wall clock lags behind a time already seen) and the device that made it.
/// Ordering is total and does not trust any device's clock to be right — only to move forward.
/// </summary>
public readonly record struct HlcTimestamp(long WallMilliseconds, int Counter, string Device) : IComparable<HlcTimestamp>
{
    private const int WallDigits = 15;
    private const int CounterDigits = 6;

    /// <summary>Fixed-width text that sorts the same way the timestamps compare, so the database can order and MAX it.</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{WallMilliseconds.ToString(new string('0', WallDigits), CultureInfo.InvariantCulture)}-{Counter.ToString(new string('0', CounterDigits), CultureInfo.InvariantCulture)}-{Device}");

    public static HlcTimestamp Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var parts = text.Split('-', 3);
        if (parts.Length != 3 || parts[0].Length != WallDigits || parts[1].Length != CounterDigits || parts[2].Length == 0)
        {
            throw new FormatException($"Not a clock timestamp: '{text}'.");
        }

        return new HlcTimestamp(
            long.Parse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture),
            int.Parse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture),
            parts[2]);
    }

    public int CompareTo(HlcTimestamp other)
    {
        var byWall = WallMilliseconds.CompareTo(other.WallMilliseconds);
        if (byWall != 0)
        {
            return byWall;
        }

        var byCounter = Counter.CompareTo(other.Counter);
        return byCounter != 0 ? byCounter : string.CompareOrdinal(Device, other.Device);
    }

    public static bool operator <(HlcTimestamp left, HlcTimestamp right) => left.CompareTo(right) < 0;

    public static bool operator >(HlcTimestamp left, HlcTimestamp right) => left.CompareTo(right) > 0;

    public static bool operator <=(HlcTimestamp left, HlcTimestamp right) => left.CompareTo(right) <= 0;

    public static bool operator >=(HlcTimestamp left, HlcTimestamp right) => left.CompareTo(right) >= 0;
}

/// <summary>
/// Hybrid logical clock (Kulkarni et al., 2014) for one device. <see cref="Tick"/> stamps a local change;
/// <see cref="Observe"/> moves the clock past a timestamp received from another device, so a later local
/// change always sorts after everything this device has already seen.
/// </summary>
public sealed class HybridLogicalClock(string device, TimeProvider time)
{
    private readonly Lock _gate = new();
    private long _wall;
    private int _counter;

    public string Device { get; } = string.IsNullOrWhiteSpace(device) || device.Contains('-', StringComparison.Ordinal)
        ? throw new ArgumentException("A device id must be non-empty and without '-'.", nameof(device))
        : device;

    public HlcTimestamp Tick()
    {
        lock (_gate)
        {
            var now = time.GetUtcNow().ToUnixTimeMilliseconds();
            if (now > _wall)
            {
                _wall = now;
                _counter = 0;
            }
            else
            {
                _counter++;
            }

            return new HlcTimestamp(_wall, _counter, Device);
        }
    }

    public void Observe(HlcTimestamp seen)
    {
        lock (_gate)
        {
            var now = time.GetUtcNow().ToUnixTimeMilliseconds();
            var wall = Math.Max(Math.Max(_wall, seen.WallMilliseconds), now);
            _counter = (wall == _wall, wall == seen.WallMilliseconds) switch
            {
                (true, true) => Math.Max(_counter, seen.Counter) + 1,
                (true, false) => _counter + 1,
                (false, true) => seen.Counter + 1,
                _ => 0,
            };
            _wall = wall;
        }
    }
}
