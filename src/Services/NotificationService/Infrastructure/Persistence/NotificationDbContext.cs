using ChangeGuard.NotificationService.Domain;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.NotificationService.Infrastructure.Persistence;

public class NotificationDbContext(DbContextOptions<NotificationDbContext> options) : DbContext(options)
{
    public DbSet<TeamSubscription> TeamSubscriptions => Set<TeamSubscription>();
    public DbSet<Notification> Notifications => Set<Notification>();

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

        builder.Entity<Notification>(notification =>
        {
            notification.Property(n => n.Id).ValueGeneratedNever();
            notification.Property(n => n.Type).HasConversion<string>().HasMaxLength(30);
            notification.Property(n => n.Title).HasMaxLength(200);
            // An event that arrives twice cannot notify the same user twice.
            notification.HasIndex(n => new { n.EventId, n.UserId }).IsUnique();
            notification.HasIndex(n => new { n.UserId, n.CreatedAt });
        });
    }
}
