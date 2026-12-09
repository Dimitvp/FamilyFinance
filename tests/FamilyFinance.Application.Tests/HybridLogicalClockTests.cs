using FamilyFinance.Application.Sync;

namespace FamilyFinance.Application.Tests;

public sealed class HybridLogicalClockTests
{
    [Fact]
    public void Ticks_AlwaysIncrease_EvenWhenTheWallClockStandsStillOrGoesBack()
    {
        var time = new ManualTime(1000);
        var clock = new HybridLogicalClock("a", time);

        var first = clock.Tick();
        var second = clock.Tick();
        time.Milliseconds = 400; // the device's clock was corrected backwards
        var third = clock.Tick();

        Assert.True(first < second && second < third);
        Assert.Equal(1000, third.WallMilliseconds);
    }

    [Fact]
    public void AfterObservingAFutureTimestamp_TheNextTickSortsAfterIt()
    {
        var clock = new HybridLogicalClock("b", new ManualTime(1000));
        var seen = new HlcTimestamp(5000, 3, "a");

        clock.Observe(seen);

        Assert.True(clock.Tick() > seen);
    }

    [Fact]
    public void TheTextForm_SortsLikeTheTimestamps_AndParsesBack()
    {
        HlcTimestamp[] stamps = [new(999, 5, "b"), new(1000, 0, "a"), new(1000, 0, "b"), new(1000, 12, "a")];

        var texts = stamps.Select(s => s.ToString()).ToList();

        Assert.Equal(texts, texts.Order(StringComparer.Ordinal));
        Assert.Equal(stamps, texts.Select(HlcTimestamp.Parse));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12-000001-a")]
    [InlineData("000000000001000-000001-")]
    public void Parse_RejectsMalformedText(string text) =>
        Assert.Throws<FormatException>(() => HlcTimestamp.Parse(text));

    [Fact]
    public void ADeviceIdWithTheSeparator_IsRejected() =>
        Assert.Throws<ArgumentException>(() => new HybridLogicalClock("a-b", TimeProvider.System));

    private sealed class ManualTime(long milliseconds) : TimeProvider
    {
        public long Milliseconds { get; set; } = milliseconds;

        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(Milliseconds);
    }
}
