namespace BoostIt.Worker.Models;

public class TrackedAccount
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public string? Bio { get; set; }
    public string? ProfileUrl { get; set; }

    public DateTime FollowedAtUtc { get; set; }
    public DateTime? FollowedBackAtUtc { get; set; }
    public DateTime? UnfollowedAtUtc { get; set; }

    public FollowStatus Status { get; set; } = FollowStatus.Followed;
    public int PostsLiked { get; set; }
    public DateTime? LastLikedAtUtc { get; set; }
    public double NicheMatchScore { get; set; }

    /// <summary>
    /// Comma-separated keywords that matched from bio/content.
    /// </summary>
    public string? MatchedKeywords { get; set; }
}

public enum FollowStatus
{
    Followed,
    FollowedBack,
    Unfollowed
}
