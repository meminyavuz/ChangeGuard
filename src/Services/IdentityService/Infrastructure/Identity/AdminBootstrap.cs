using ChangeGuard.IdentityService.Infrastructure.Persistence;
using ChangeGuard.Messaging;
using Microsoft.AspNetCore.Identity;

namespace ChangeGuard.IdentityService.Infrastructure.Identity;

public static class AdminBootstrap
{
    public static async Task GrantConfiguredAdminAsync(this WebApplication app)
    {
        var email = app.Configuration["Identity:AdminEmail"];
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        using var scope = app.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            app.Logger.LogWarning("The user in 'Identity:AdminEmail' is not registered; no admin role was granted.");
            return;
        }

        if (await userManager.IsInRoleAsync(user, RoleNames.Admin))
        {
            return;
        }

        if (!user.EmailConfirmed)
        {
            app.Logger.LogWarning("The user in 'Identity:AdminEmail' has not proven to own the address; no admin role was granted.");
            return;
        }

        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var result = await userManager.AddToRoleAsync(user, RoleNames.Admin);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Could not grant the admin role: {result}");
        }

        db.AddEvent("role.granted", EventActor.System, new RoleEvent(user.Id, user.Email!, RoleNames.Admin));
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
    }
}
