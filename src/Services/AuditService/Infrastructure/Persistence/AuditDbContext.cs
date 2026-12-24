using ChangeGuard.AuditService.Domain;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.AuditService.Infrastructure.Persistence;

public class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<AuditEntry>(entry =>
        {
            entry.Property(e => e.Id).ValueGeneratedNever();
            entry.Property(e => e.Type).HasMaxLength(100);
            entry.Property(e => e.ActorName).HasMaxLength(256);
            entry.Property(e => e.Details).HasColumnType("jsonb");
            entry.HasIndex(e => e.OccurredAt);
            entry.HasIndex(e => new { e.ActorId, e.OccurredAt });
        });
    }
}
