using ChangeGuard.ChangeRequestService.Domain;
using ChangeGuard.Messaging;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.ChangeRequestService.Infrastructure.Persistence;

public class ChangeRequestDbContext(DbContextOptions<ChangeRequestDbContext> options) : DbContext(options)
{
    public DbSet<ChangeRequest> ChangeRequests => Set<ChangeRequest>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.AddOutbox();

        builder.Entity<ChangeRequest>(request =>
        {
            request.Property(r => r.Id).ValueGeneratedNever();
            request.Property(r => r.Title).HasMaxLength(ChangeRequest.TitleMaxLength);
            request.Property(r => r.Reason).HasMaxLength(ChangeRequest.ReasonMaxLength);
            request.Property(r => r.OwnerEmail).HasMaxLength(256);
            request.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            request.HasIndex(r => new { r.OwnerId, r.CreatedAt });
            // PostgreSQL changes the hidden xmin column on every update, so a save based on stale data fails.
            request.Property<uint>("Version").IsRowVersion();
            request.HasMany(r => r.Assets).WithOne().HasForeignKey(a => a.ChangeRequestId);
        });

        builder.Entity<ChangeRequestAsset>(asset =>
        {
            asset.ToTable("ChangeRequestAssets");
            asset.HasKey(a => new { a.ChangeRequestId, a.AssetId });
            asset.Property(a => a.AssetId).ValueGeneratedNever();
            asset.Property(a => a.Name).HasMaxLength(200);
            asset.Property(a => a.Type).HasMaxLength(20);
        });
    }
}
