using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using WoWiki.Auth.Api.Data;

namespace WoWiki.Auth.Api.Identity;

public static class IdentityDataInitializer
{
    private static readonly string[] Roles = ["user", "moderator", "admin"];

    public static async Task InitializeIdentityDatabaseAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await database.Database.MigrateAsync();

        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var result = await roleManager.CreateAsync(new IdentityRole(role));
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException($"Unable to create identity role '{role}'.");
                }
            }
        }

        if (!scope.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment()) return;

        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var adminPassword = configuration["Auth:StarterAdminPassword"];
        var userPassword = configuration["Auth:StarterUserPassword"];
        if (string.IsNullOrWhiteSpace(adminPassword) && string.IsNullOrWhiteSpace(userPassword)) return;

        await using var transaction = await database.Database.BeginTransactionAsync();
        if (await database.Users.AnyAsync()) return;

        if (string.IsNullOrWhiteSpace(adminPassword) || string.IsNullOrWhiteSpace(userPassword) || adminPassword == userPassword)
        {
            throw new InvalidOperationException("Set Auth__StarterAdminPassword and Auth__StarterUserPassword to different passwords to create starter accounts.");
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        await CreateStarterAccountAsync(userManager, "admin@wowiki.local", "WoWiki Admin", "admin", adminPassword);
        await CreateStarterAccountAsync(userManager, "user@wowiki.local", "WoWiki User", "user", userPassword);
        await transaction.CommitAsync();
    }

    private static async Task CreateStarterAccountAsync(UserManager<ApplicationUser> userManager, string email, string displayName, string role, string password)
    {
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = displayName };
        var result = await userManager.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Unable to create starter {role} account: {string.Join(", ", result.Errors.Select(error => error.Code))}.");
        }

        if (!(await userManager.AddToRoleAsync(user, role)).Succeeded)
        {
            throw new InvalidOperationException($"Unable to assign the '{role}' role to its starter account.");
        }
    }
}
