using ChangeGuard.CatalogService.Domain;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.CatalogService.Infrastructure.Persistence;

public class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<Asset> Assets => Set<Asset>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Asset>(asset =>
        {
            asset.Property(a => a.Id).ValueGeneratedNever();
            asset.Property(a => a.Name).HasMaxLength(Asset.NameMaxLength);
            asset.Property(a => a.NormalizedName).HasMaxLength(Asset.NameMaxLength);
            asset.Property(a => a.Type).HasConversion<string>().HasMaxLength(20);
            asset.Property(a => a.OwnerTeam).HasMaxLength(Asset.OwnerTeamMaxLength);
            asset.HasIndex(a => new { a.Type, a.NormalizedName }).IsUnique();
        });
    }
}
