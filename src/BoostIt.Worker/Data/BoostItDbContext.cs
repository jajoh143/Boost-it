using Microsoft.EntityFrameworkCore;
using BoostIt.Worker.Models;

namespace BoostIt.Worker.Data;

public class BoostItDbContext : DbContext
{
    public DbSet<TrackedAccount> TrackedAccounts => Set<TrackedAccount>();
    public DbSet<ActionLog> ActionLogs => Set<ActionLog>();
    public DbSet<RunHistory> RunHistories => Set<RunHistory>();

    public BoostItDbContext(DbContextOptions<BoostItDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TrackedAccount>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Username).IsUnique();
            entity.HasIndex(e => e.Status);
            entity.HasIndex(e => e.FollowedAtUtc);
        });

        modelBuilder.Entity<ActionLog>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.PerformedAtUtc);
            entity.HasIndex(e => e.ActionType);
        });

        modelBuilder.Entity<RunHistory>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.StartedAtUtc);
        });
    }
}
