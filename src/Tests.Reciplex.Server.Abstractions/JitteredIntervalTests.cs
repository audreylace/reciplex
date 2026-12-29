namespace Reciplex.Server.Abstractions;

public class JitteredIntervalTests
{
    [Fact]
    public void GetDelay_WithSkew_ReturnsDelayWithinAllowedRange()
    {
        JitteredInterval interval = new(
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(10),
            TimeProvider.System
        );

        interval.GetDelay(); // consume the initial delay
        for (int i = 0; i < 100; i++)
        {
            TimeSpan delay = interval.GetDelay();

            Assert.InRange(delay, TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(70));
        }
    }

    [Fact]
    public void GetDelay_WithoutSkew_ReturnsFrequency()
    {
        JitteredInterval interval = new(
            TimeSpan.FromSeconds(60),
            TimeSpan.Zero,
            TimeProvider.System
        );

        interval.GetDelay(); // consume the initial delay
        TimeSpan delay = interval.GetDelay();

        Assert.Equal(TimeSpan.FromSeconds(60), delay);
    }

    [Fact]
    public void GetDelay_FirstCall_ReturnsDelayWithinFrequency()
    {
        for (int i = 0; i < 100; i++)
        {
            JitteredInterval interval = new(
                TimeSpan.FromSeconds(60),
                TimeSpan.FromSeconds(10),
                TimeProvider.System
            );

            TimeSpan delay = interval.GetDelay();

            Assert.InRange(delay, TimeSpan.Zero, TimeSpan.FromSeconds(60) - TimeSpan.FromTicks(1));
        }
    }

    [Fact]
    public void Constructor_NonPositiveFrequency_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new JitteredInterval(TimeSpan.Zero, TimeSpan.Zero, TimeProvider.System)
        );
    }

    [Fact]
    public void Constructor_NegativeSkew_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new JitteredInterval(
                TimeSpan.FromSeconds(60),
                TimeSpan.FromSeconds(-1),
                TimeProvider.System
            )
        );
    }

    [Fact]
    public void Constructor_SkewNotLessThanFrequency_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new JitteredInterval(
                TimeSpan.FromSeconds(60),
                TimeSpan.FromSeconds(60),
                TimeProvider.System
            )
        );
    }

    [Fact]
    public async Task WaitAsync_CancelledToken_ThrowsOperationCanceledException()
    {
        JitteredInterval interval = new(
            TimeSpan.FromSeconds(60),
            TimeSpan.FromSeconds(10),
            TimeProvider.System
        );
        using CancellationTokenSource cancellationTokenSource = new();
        await cancellationTokenSource.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            interval.WaitAsync(cancellationTokenSource.Token)
        );
    }
}
