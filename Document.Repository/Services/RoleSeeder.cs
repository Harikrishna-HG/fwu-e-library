using Document.Repository.Data;
using Microsoft.AspNetCore.Identity;

namespace Document.Repository.Services;

public static class RoleSeeder
{
    public static async Task SeedAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var roleName in new[] { "Admin", "Student", "CollegeAdmin", "SuperAdmin" })
        {
            if (!await roleManager.RoleExistsAsync(roleName))
            {
                await roleManager.CreateAsync(new IdentityRole(roleName));
            }
        }

        await SeedSuperAdminAsync(services, configuration["Seed:SuperAdminEmail"], logger);
    }

    /// <summary>
    /// Promotes one registered user, and only while no SuperAdmin exists, so leaving the
    /// setting in place can never undo a later role change.
    /// </summary>
    private static async Task SeedSuperAdminAsync(IServiceProvider services, string? email, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        if ((await userManager.GetUsersInRoleAsync("SuperAdmin")).Count > 0)
        {
            return;
        }

        var user = await userManager.FindByEmailAsync(email.Trim());
        if (user == null)
        {
            logger.LogWarning("Seed:SuperAdminEmail is set but that account is not registered yet. Register it, then restart.");
            return;
        }

        // Without this, anyone could register the configured address before its owner does.
        if (userManager.Options.SignIn.RequireConfirmedEmail && !user.EmailConfirmed)
        {
            logger.LogWarning("Seed:SuperAdminEmail is set but that account has not confirmed its email. Confirm it, then restart.");
            return;
        }

        var result = await userManager.AddToRoleAsync(user, "SuperAdmin");
        if (!result.Succeeded)
        {
            logger.LogError("Could not promote the configured SuperAdmin: {Errors}",
                string.Join("; ", result.Errors.Select(e => e.Description)));
            return;
        }

        if (await userManager.IsInRoleAsync(user, "Student"))
        {
            await userManager.RemoveFromRoleAsync(user, "Student");
        }

        logger.LogInformation("Promoted the configured account to SuperAdmin.");
    }
}
