using ChangeGuard.IdentityService.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using ChangeGuard.Messaging;
using Microsoft.EntityFrameworkCore;

namespace ChangeGuard.IdentityService.Infrastructure.Persistence;

public class IdentityDbContext(DbContextOptions<IdentityDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<RegistrationRequest> RegistrationRequests => Set<RegistrationRequest>();
    public DbSet<PasswordResetRequest> PasswordResetRequests => Set<PasswordResetRequest>();
    public DbSet<ApiClient> ApiClients => Set<ApiClient>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.AddOutbox();

        builder.Entity<ApplicationUser>()
            .HasIndex(user => user.NormalizedEmail)
            .HasDatabaseName("EmailIndex")
            .IsUnique();

        builder.Entity<RegistrationRequest>(request =>
        {
            request.Property(r => r.Id).ValueGeneratedNever();
            request.Property(r => r.Email).HasMaxLength(256);
            request.Property(r => r.NormalizedEmail).HasMaxLength(256);
            request.HasIndex(r => new { r.NormalizedEmail, r.CreatedAt });
            request.HasIndex(r => r.CodeHash).IsUnique();
        });

        builder.Entity<PasswordResetRequest>(request =>
        {
            request.Property(r => r.Id).ValueGeneratedNever();
            request.Property(r => r.NormalizedEmail).HasMaxLength(256);
            request.HasIndex(r => new { r.NormalizedEmail, r.CreatedAt });
            request.HasIndex(r => r.CodeHash).IsUnique();
        });

        builder.Entity<ApiClient>(client =>
        {
            client.Property(c => c.Id).ValueGeneratedNever();
            client.Property(c => c.Name).HasMaxLength(ApiClient.NameMaxLength);
            client.HasIndex(c => c.Name).IsUnique();
        });

        builder.Entity<IdentityRole<Guid>>().HasData(
            new IdentityRole<Guid>
            {
                Id = new Guid("0b5c4f0e-6a3d-4c53-9d0a-2f7f3f1c8a01"),
                Name = RoleNames.Admin,
                NormalizedName = "ADMIN",
                ConcurrencyStamp = "0b5c4f0e-6a3d-4c53-9d0a-2f7f3f1c8a01"
            },
            new IdentityRole<Guid>
            {
                Id = new Guid("7d1e9b62-58c4-4f0b-8e36-c4a95d20be02"),
                Name = RoleNames.User,
                NormalizedName = "USER",
                ConcurrencyStamp = "7d1e9b62-58c4-4f0b-8e36-c4a95d20be02"
            },
            new IdentityRole<Guid>
            {
                Id = new Guid("c2a7f3d8-1b46-4e9a-a5d1-93e80b6f7c03"),
                Name = RoleNames.Approver,
                NormalizedName = "APPROVER",
                ConcurrencyStamp = "c2a7f3d8-1b46-4e9a-a5d1-93e80b6f7c03"
            });
    }
}
