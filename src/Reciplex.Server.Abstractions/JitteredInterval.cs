namespace Reciplex.Server.Abstractions;

/// <summary>
/// Produces randomized delays around a nominal interval so independent background loops do not
/// keep polling in lockstep.
/// </summary>
public sealed class JitteredInterval
{
    private readonly TimeSpan _frequency;
    private readonly TimeSpan _skew;
    private readonly TimeProvider _timeProvider;
    private bool _isFirst = true;

    /// <summary>
    /// Creates a jittered interval
    /// </summary>
    /// <param name="frequency">nominal delay between iterations</param>
    /// <param name="skew">maximum amount each delay may deviate from the frequency</param>
    /// <param name="timeProvider">time provider used for waiting</param>
    public JitteredInterval(TimeSpan frequency, TimeSpan skew, TimeProvider timeProvider)
    {
        if (frequency <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(frequency),
                frequency,
                "Frequency must be positive."
            );
        }
        if (skew < TimeSpan.Zero || skew >= frequency)
        {
            throw new ArgumentOutOfRangeException(
                nameof(skew),
                skew,
                "Skew must be non-negative and less than the frequency."
            );
        }

        _frequency = frequency;
        _skew = skew;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// Gets the delay before the next iteration. The first call returns a delay spread across the
    /// frequency to stagger startup; subsequent calls return a delay around the frequency.
    /// </summary>
    /// <returns>a randomized delay</returns>
    public TimeSpan GetDelay()
    {
        if (_isFirst)
        {
            _isFirst = false;
            return TimeSpan.FromTicks(Random.Shared.NextInt64(_frequency.Ticks));
        }

        if (_skew == TimeSpan.Zero)
        {
            return _frequency;
        }

        long minimumTicks = _frequency.Ticks - _skew.Ticks;
        long maximumTicks = _frequency.Ticks + _skew.Ticks;
        return TimeSpan.FromTicks(Random.Shared.NextInt64(minimumTicks, maximumTicks + 1));
    }

    /// <summary>
    /// Waits for the delay before the next iteration
    /// </summary>
    /// <param name="ct">cancels the wait</param>
    public Task WaitAsync(CancellationToken ct)
    {
        return Task.Delay(GetDelay(), _timeProvider, ct);
    }
}
