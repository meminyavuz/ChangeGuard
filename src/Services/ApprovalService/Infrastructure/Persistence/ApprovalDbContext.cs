using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.ApprovalService.Infrastructure.Persistence;

public class ApprovalDbContext(DbContextOptions<ApprovalDbContext> options) : DbContext(options)
{
}
