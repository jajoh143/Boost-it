using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using BoostIt.Worker.Configuration;
using BoostIt.Worker.Data;
using BoostIt.Worker.Models;

namespace BoostIt.Worker.Services;

/// <summary>
/// The main background worker that runs every N hours to:
/// 1. Discover new accounts from hashtags and seed accounts
/// 2. Score and follow matching accounts + like their posts
/// 3. Check existing follows for reciprocation
/// 4. Unfollow non-reciprocal accounts after the configured grace period
/// </summary>
public class EngagementWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly SchedulerSettings _schedulerSettings;
    private readonly ILogger<EngagementWorker> _logger;

    public EngagementWorker(
        IServiceProvider serviceProvider,
        IOptions<SchedulerSettings> schedulerSettings,
        ILogger<EngagementWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _schedulerSettings = schedulerSettings.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "BoostIt Engagement Worker started. Running every {Hours} hours",
            _schedulerSettings.IntervalHours);

        // Small initial delay to let the app fully start
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunCycleAsync(stoppingToken);

            _logger.LogInformation(
                "Cycle complete. Next run in {Hours} hours", _schedulerSettings.IntervalHours);

            await Task.Delay(
                TimeSpan.FromHours(_schedulerSettings.IntervalHours), stoppingToken);
        }
    }

    private async Task RunCycleAsync(CancellationToken ct)
    {
        using var scope = _serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BoostItDbContext>();
        var instagram = scope.ServiceProvider.GetRequiredService<InstagramClientService>();
        var matcher = scope.ServiceProvider.GetRequiredService<NicheMatcherService>();
        var rateLimiter = scope.ServiceProvider.GetRequiredService<RateLimiter>();
        var nicheSettings = scope.ServiceProvider.GetRequiredService<IOptions<NicheSettings>>().Value;

        var run = new RunHistory { StartedAtUtc = DateTime.UtcNow };
        db.RunHistories.Add(run);
        await db.SaveChangesAsync(ct);

        try
        {
            // 1. Login
            instagram.InitializeBrowser();
            if (!await instagram.LoginAsync(ct))
            {
                run.ErrorSummary = "Login failed";
                run.CompletedAtUtc = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                return;
            }

            // 2. Discover accounts
            var allDiscovered = new List<DiscoveredAccount>();

            foreach (var hashtag in nicheSettings.Hashtags)
            {
                if (ct.IsCancellationRequested) break;
                var found = await instagram.DiscoverFromHashtagAsync(hashtag, 10, ct);
                allDiscovered.AddRange(found);
                await rateLimiter.WaitAsync(ct);
            }

            foreach (var seed in nicheSettings.SeedAccounts)
            {
                if (ct.IsCancellationRequested) break;
                var found = await instagram.DiscoverFromFollowersAsync(seed, 10, ct);
                allDiscovered.AddRange(found);
                await rateLimiter.WaitAsync(ct);
            }

            run.AccountsDiscovered = allDiscovered.Count;
            _logger.LogInformation("Discovered {Count} accounts this cycle", allDiscovered.Count);

            // 3. Score, filter, and follow new accounts
            int followed = 0;
            int totalLiked = 0;

            foreach (var account in allDiscovered)
            {
                if (ct.IsCancellationRequested) break;
                if (followed >= _schedulerSettings.MaxFollowsPerCycle) break;
                if (!rateLimiter.CanPerformAction()) break;

                // Skip if already tracked
                var existing = await db.TrackedAccounts
                    .FirstOrDefaultAsync(a => a.Username == account.Username, ct);
                if (existing != null) continue;

                // Score niche match
                var (score, keywords) = matcher.ScoreAccount(account.Bio, account.FullName);
                if (!matcher.MeetsThreshold(score))
                {
                    _logger.LogDebug("Skipping @{Username} - score {Score:F2} below threshold",
                        account.Username, score);
                    continue;
                }

                // Follow
                await rateLimiter.WaitAsync(ct);
                var followSuccess = await instagram.FollowUserAsync(account.Username, ct);
                rateLimiter.RecordAction();

                LogAction(db, ActionType.Follow, account.Username, followSuccess);

                if (followSuccess)
                {
                    followed++;

                    // Track the account
                    db.TrackedAccounts.Add(new TrackedAccount
                    {
                        Username = account.Username,
                        FullName = account.FullName,
                        Bio = account.Bio,
                        FollowedAtUtc = DateTime.UtcNow,
                        Status = FollowStatus.Followed,
                        NicheMatchScore = score,
                        MatchedKeywords = string.Join(", ", keywords)
                    });
                    await db.SaveChangesAsync(ct);

                    // Like their recent posts
                    if (totalLiked < _schedulerSettings.MaxLikesPerCycle)
                    {
                        await rateLimiter.WaitAsync(ct);
                        var likesCount = await instagram.LikeRecentPostsAsync(
                            account.Username, 2, ct);
                        rateLimiter.RecordAction();
                        totalLiked += likesCount;

                        if (likesCount > 0)
                        {
                            var tracked = await db.TrackedAccounts
                                .FirstAsync(a => a.Username == account.Username, ct);
                            tracked.PostsLiked += likesCount;
                            tracked.LastLikedAtUtc = DateTime.UtcNow;
                            await db.SaveChangesAsync(ct);

                            LogAction(db, ActionType.Like, account.Username, true);
                        }
                    }
                }
            }

            run.AccountsFollowed = followed;
            run.PostsLiked = totalLiked;

            // 4. Check for reciprocation and unfollow stale non-reciprocals
            int unfollowed = 0;
            var cutoffDate = DateTime.UtcNow.AddDays(-_schedulerSettings.UnfollowAfterDays);

            var staleFollows = await db.TrackedAccounts
                .Where(a => a.Status == FollowStatus.Followed && a.FollowedAtUtc < cutoffDate)
                .OrderBy(a => a.FollowedAtUtc)
                .Take(_schedulerSettings.MaxUnfollowsPerCycle)
                .ToListAsync(ct);

            foreach (var account in staleFollows)
            {
                if (ct.IsCancellationRequested) break;
                if (!rateLimiter.CanPerformAction()) break;

                await rateLimiter.WaitAsync(ct);
                var followsBack = await instagram.DoesUserFollowBackAsync(account.Username, ct);
                rateLimiter.RecordAction();

                if (followsBack)
                {
                    account.Status = FollowStatus.FollowedBack;
                    account.FollowedBackAtUtc = DateTime.UtcNow;
                    _logger.LogInformation("@{Username} follows back!", account.Username);
                }
                else
                {
                    // Unfollow
                    await rateLimiter.WaitAsync(ct);
                    var unfollowSuccess = await instagram.UnfollowUserAsync(account.Username, ct);
                    rateLimiter.RecordAction();

                    if (unfollowSuccess)
                    {
                        account.Status = FollowStatus.Unfollowed;
                        account.UnfollowedAtUtc = DateTime.UtcNow;
                        unfollowed++;
                        _logger.LogInformation(
                            "Unfollowed @{Username} (no follow-back after {Days} days)",
                            account.Username, _schedulerSettings.UnfollowAfterDays);
                    }

                    LogAction(db, ActionType.Unfollow, account.Username, unfollowSuccess);
                }

                await db.SaveChangesAsync(ct);
            }

            run.AccountsUnfollowed = unfollowed;

            _logger.LogInformation(
                "Cycle summary: Discovered={Discovered}, Followed={Followed}, " +
                "Liked={Liked}, Unfollowed={Unfollowed}",
                run.AccountsDiscovered, run.AccountsFollowed,
                run.PostsLiked, run.AccountsUnfollowed);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cycle failed with error");
            run.ErrorSummary = ex.Message;
        }
        finally
        {
            run.CompletedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            instagram.Dispose();
        }
    }

    private static void LogAction(BoostItDbContext db, ActionType type, string username, bool success)
    {
        db.ActionLogs.Add(new ActionLog
        {
            ActionType = type,
            TargetUsername = username,
            Success = success,
            PerformedAtUtc = DateTime.UtcNow
        });
    }
}
