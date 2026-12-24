using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.ChangeRequestService.Infrastructure.Persistence;

public class ChangeRequestDbContext(DbContextOptions<ChangeRequestDbContext> options) : DbContext(options)
{
}
