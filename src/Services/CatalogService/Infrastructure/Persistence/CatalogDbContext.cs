using ChangeGuard.CatalogService.Domain;
using ChangeGuard.Messaging;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.CatalogService.Infrastructure.Persistence;

public class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<AssetColumn> AssetColumns => Set<AssetColumn>();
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

        builder.Entity<AssetDependency>(dependency =>
        {
            dependency.HasKey(d => new { d.AssetId, d.DependsOnId });
            dependency.HasOne<Asset>().WithMany().HasForeignKey(d => d.AssetId).OnDelete(DeleteBehavior.Cascade);
            dependency.HasOne<Asset>().WithMany().HasForeignKey(d => d.DependsOnId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
