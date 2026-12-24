using ChangeGuard.NotificationService.Domain;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.NotificationService.Infrastructure.Persistence;

public class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options)
{
    public DbSet<TeamSubscription> TeamSubscriptions => Set<TeamSubscription>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<TeamSubscription>(subscription =>
        {
            subscription.Property(s => s.Id).ValueGeneratedNever();
            subscription.Property(s => s.Team).HasMaxLength(TeamSubscription.TeamMaxLength);
            subscription.Property(s => s.NormalizedTeam).HasMaxLength(TeamSubscription.TeamMaxLength);
            // Starts with the team because an event looks for the followers of its teams.
            subscription.HasIndex(s => new { s.NormalizedTeam, s.UserId }).IsUnique();
            subscription.HasIndex(s => s.UserId);
        });
    }
}
