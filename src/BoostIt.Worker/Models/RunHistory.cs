namespace BoostIt.Worker.Models;

public class RunHistory
{
    public int Id { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public int AccountsDiscovered { get; set; }
    public int AccountsFollowed { get; set; }
    public int PostsLiked { get; set; }
    public int AccountsUnfollowed { get; set; }
    public string? ErrorSummary { get; set; }
}
