using System.Text.Json;
using ChangeGuard.ApprovalService.Domain;
using ChangeGuard.Messaging;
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
            approval.Ignore(a => a.AffectedTeams);
            approval.HasMany(a => a.Decisions).WithOne().HasForeignKey(d => d.ApprovalId);
            // Every decision updates the approval row, which changes the hidden xmin column,
            // so two simultaneous decisions cannot both be based on the same count.
            approval.Property<uint>("Version").IsRowVersion();
        });

        builder.AddOutbox();

        builder.Entity<ApprovalDecision>(decision =>
        {
            decision.ToTable("ApprovalDecisions");
            decision.HasKey(d => new { d.ApprovalId, d.ApproverId });
            decision.Property(d => d.ApproverId).ValueGeneratedNever();
            decision.Property(d => d.ApproverEmail).HasMaxLength(256);
            decision.Property(d => d.Outcome).HasConversion<string>().HasMaxLength(20);
            decision.Property(d => d.Comment).HasMaxLength(ApprovalDecision.CommentMaxLength);
        });
    }
}
