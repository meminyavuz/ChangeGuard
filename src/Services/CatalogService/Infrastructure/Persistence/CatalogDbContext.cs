using ChangeGuard.CatalogService.Domain;
using ChangeGuard.Messaging;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.CatalogService.Infrastructure.Persistence;

public class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetColumn> AssetColumns => Set<AssetColumn>();
    public DbSet<DatabaseUser> DatabaseUsers => Set<DatabaseUser>();
    public DbSet<ObservedColumn> ObservedColumns => Set<ObservedColumn>();
    public DbSet<QueryStatistics> QueryStatistics => Set<QueryStatistics>();
    public DbSet<AssetDependency> AssetDependencies => Set<AssetDependency>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.AddOutbox();

        builder.Entity<Asset>(asset =>
        {
            asset.Property(a => a.Id).ValueGeneratedNever();
            asset.Property(a => a.Name).HasMaxLength(Asset.NameMaxLength);
            asset.Property(a => a.NormalizedName).HasMaxLength(Asset.NameMaxLength);
            asset.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);
            asset.Property(a => a.OwnerTeam).HasMaxLength(Asset.OwnerTeamMaxLength);
            asset.HasIndex(a => new { a.Type, a.NormalizedName }).IsUnique();
            asset.Property(a => a.ImportedFrom).HasMaxLength(63);
            asset.Property(a => a.ImportedAs).HasMaxLength(127);
            asset.HasIndex(a => new { a.ImportedFrom, a.ImportedAs }).IsUnique();
        });

        builder.Entity<AssetColumn>(column =>
        {
            column.HasKey(c => new { c.AssetId, c.Name });
            column.HasOne<Asset>().WithMany().HasForeignKey(c => c.AssetId).OnDelete(DeleteBehavior.Cascade);
            column.Property(c => c.Name).HasMaxLength(AssetColumn.NameMaxLength);
            column.Property(c => c.DataType).HasMaxLength(AssetColumn.DataTypeMaxLength);
        });

        builder.Entity<DatabaseUser>(user =>
        {
            user.HasKey(u => new { u.Database, u.Name });
            user.Property(u => u.Database).HasMaxLength(63);
            user.Property(u => u.Name).HasMaxLength(63);
            // Without its service nobody knows anymore what the user is.
            user.HasOne<Asset>().WithMany().HasForeignKey(u => u.AssetId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ObservedColumn>(column =>
        {
            column.HasKey(c => new { c.AssetId, c.DependsOnId, c.Name });
            column.HasOne<AssetDependency>().WithMany()
                .HasForeignKey(c => new { c.AssetId, c.DependsOnId }).OnDelete(DeleteBehavior.Cascade);
            column.Property(c => c.Name).HasMaxLength(AssetColumn.NameMaxLength);
        });

        builder.Entity<QueryStatistics>(statistics =>
        {
            statistics.HasKey(s => s.Database);
            statistics.Property(s => s.Database).HasMaxLength(63);
        });

        builder.Entity<AssetDependency>(dependency =>
        {
            dependency.HasKey(d => new { d.AssetId, d.DependsOnId });
            dependency.HasOne<Asset>().WithMany().HasForeignKey(d => d.AssetId).OnDelete(DeleteBehavior.Cascade);
            dependency.HasOne<Asset>().WithMany().HasForeignKey(d => d.DependsOnId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
