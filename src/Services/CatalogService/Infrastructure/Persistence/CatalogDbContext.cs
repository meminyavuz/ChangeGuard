using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.CatalogService.Infrastructure.Persistence;

public class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
}
