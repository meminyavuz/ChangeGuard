using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.IdentityService.Infrastructure.Persistence;

public class IdentityDbContext(DbContextOptions<IdentityDbContext> options)
    : DbContext(options)
{
}
