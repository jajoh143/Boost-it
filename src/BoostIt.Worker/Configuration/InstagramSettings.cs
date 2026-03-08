namespace BoostIt.Worker.Configuration;

public class InstagramSettings
{
    public const string SectionName = "Instagram";

    /// <summary>Your Instagram username.</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>Your Instagram password.</summary>
    public string Password { get; set; } = string.Empty;
}

public class SchedulerSettings
{
    public const string SectionName = "Scheduler";

    /// <summary>Interval in hours between each run cycle.</summary>
    public int IntervalHours { get; set; } = 3;

    /// <summary>Maximum accounts to follow per cycle.</summary>
    public int MaxFollowsPerCycle { get; set; } = 10;

    /// <summary>Maximum posts to like per cycle.</summary>
    public int MaxLikesPerCycle { get; set; } = 20;

    /// <summary>Days to wait before unfollowing non-reciprocal accounts.</summary>
    public int UnfollowAfterDays { get; set; } = 5;

    /// <summary>Maximum accounts to unfollow per cycle.</summary>
    public int MaxUnfollowsPerCycle { get; set; } = 8;
}

public class NicheSettings
{
    public const string SectionName = "Niche";

    /// <summary>Hashtags to discover accounts from.</summary>
    public List<string> Hashtags { get; set; } = new();

    /// <summary>Keywords to match in bios and captions.</summary>
    public List<string> BioKeywords { get; set; } = new();

    /// <summary>Seed accounts whose followers to scan.</summary>
    public List<string> SeedAccounts { get; set; } = new();

    /// <summary>Minimum match score (0.0-1.0) to follow an account.</summary>
    public double MinMatchScore { get; set; } = 0.3;
}

public class RateLimitSettings
{
    public const string SectionName = "RateLimit";

    /// <summary>Minimum delay between actions in seconds.</summary>
    public int MinDelaySeconds { get; set; } = 30;

    /// <summary>Maximum delay between actions in seconds.</summary>
    public int MaxDelaySeconds { get; set; } = 90;

    /// <summary>Maximum total actions per hour.</summary>
    public int MaxActionsPerHour { get; set; } = 20;
}
