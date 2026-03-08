using Microsoft.Extensions.Options;
using BoostIt.Worker.Configuration;

namespace BoostIt.Worker.Services;

/// <summary>
/// Enforces human-like random delays between Instagram actions
/// and tracks hourly action counts to stay under limits.
/// </summary>
public class RateLimiter
{
    private readonly RateLimitSettings _settings;
    private readonly ILogger<RateLimiter> _logger;
    private readonly Random _random = new();
    private readonly Queue<DateTime> _actionTimestamps = new();

    public RateLimiter(IOptions<RateLimitSettings> settings, ILogger<RateLimiter> logger)
    {
        _settings = settings.Value;
        _logger = logger;
    }

    /// <summary>
    /// Waits a random delay between min and max configured seconds.
    /// </summary>
    public async Task WaitAsync(CancellationToken ct = default)
    {
        var delaySeconds = _random.Next(_settings.MinDelaySeconds, _settings.MaxDelaySeconds + 1);
        _logger.LogDebug("Rate limiter: waiting {Delay}s before next action", delaySeconds);
        await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct);
    }

    /// <summary>
    /// Returns true if we can perform another action this hour.
    /// </summary>
    public bool CanPerformAction()
    {
        PruneOldTimestamps();
        return _actionTimestamps.Count < _settings.MaxActionsPerHour;
    }

    /// <summary>
    /// Records that an action was performed now.
    /// </summary>
    public void RecordAction()
    {
        _actionTimestamps.Enqueue(DateTime.UtcNow);
        PruneOldTimestamps();
        _logger.LogDebug("Actions in last hour: {Count}/{Max}",
            _actionTimestamps.Count, _settings.MaxActionsPerHour);
    }

    public int ActionsRemainingThisHour()
    {
        PruneOldTimestamps();
        return Math.Max(0, _settings.MaxActionsPerHour - _actionTimestamps.Count);
    }

    private void PruneOldTimestamps()
    {
        var oneHourAgo = DateTime.UtcNow.AddHours(-1);
        while (_actionTimestamps.Count > 0 && _actionTimestamps.Peek() < oneHourAgo)
        {
            _actionTimestamps.Dequeue();
        }
    }
}
