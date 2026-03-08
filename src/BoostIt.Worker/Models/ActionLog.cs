namespace BoostIt.Worker.Models;

public class ActionLog
{
    public int Id { get; set; }
    public ActionType ActionType { get; set; }
    public string TargetUsername { get; set; } = string.Empty;
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime PerformedAtUtc { get; set; } = DateTime.UtcNow;
}

public enum ActionType
{
    Follow,
    Unfollow,
    Like,
    Discover
}
