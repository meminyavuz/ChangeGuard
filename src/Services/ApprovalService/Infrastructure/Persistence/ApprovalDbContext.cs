using System.Text.Json;
using ChangeGuard.ApprovalService.Domain;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.ApprovalService.Infrastructure.Persistence;

public class ApprovalDbContext(DbContextOptions<ApprovalDbContext> options) : DbContext(options)
{
    public DbSet<Approval> Approvals => Set<Approval>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Approval>(approval =>
        {
            approval.Property(a => a.Id).ValueGeneratedNever();
            approval.Property(a => a.Title).HasMaxLength(200);
            approval.Property(a => a.RequesterEmail).HasMaxLength(256);
            approval.Property(a => a.StartedByEmail).HasMaxLength(256);
            approval.Property(a => a.Risk).HasConversion<string>().HasMaxLength(20);
            approval.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
            approval.Property(a => a.Impact)
                .HasColumnType("jsonb")
                .HasConversion(
                    impact => JsonSerializer.Serialize(impact, JsonSerializerOptions.Web),
                    json => JsonSerializer.Deserialize<ImpactSnapshot>(json, JsonSerializerOptions.Web)!);
            approval.HasIndex(a => a.ChangeRequestId).IsUnique();
            approval.HasIndex(a => new { a.Status, a.StartedAt });
        });
    }
}
