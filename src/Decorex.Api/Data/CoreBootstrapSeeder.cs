using Decorex.Api.Domain.Entities;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Data;

/// <summary>
/// Always-safe bootstrap seeder for fresh installations (including Empty Store & Production):
/// - Applies pending EF Core migrations
/// - Ensures Identity roles (Owner, Seller, Customer)
/// - Ensures Vietnam two-tier reference localities & GHN mappings
/// - Bootstraps the initial Owner account ONLY if zero Owners exist
/// NEVER seeds sample products, categories, occasions, packing profiles, commercial settings, or transactions.
/// </summary>
public static class CoreBootstrapSeeder
{
    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        await db.Database.MigrateAsync();

        foreach (var role in new[] { AppRoles.Owner, AppRoles.Seller, AppRoles.Customer })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        // Reference two-tier Vietnam locality data (Province -> Ward, NO legacy district)
        if (!await db.LocalityProvinces.AnyAsync())
        {
            db.LocalityProvinces.AddRange(
                new LocalityProvince { Code = "VN-HN", NameVi = "Thành phố Hà Nội", NameEn = "Ha Noi City" },
                new LocalityProvince { Code = "VN-HCM", NameVi = "Thành phố Hồ Chí Minh", NameEn = "Ho Chi Minh City" },
                new LocalityProvince { Code = "VN-DN", NameVi = "Thành phố Đà Nẵng", NameEn = "Da Nang City" }
            );
            db.LocalityWards.AddRange(
                new LocalityWard { Code = "VN-HN-001", ProvinceCode = "VN-HN", NameVi = "Phường Hoàn Kiếm", NameEn = "Hoan Kiem Ward" },
                new LocalityWard { Code = "VN-HN-002", ProvinceCode = "VN-HN", NameVi = "Phường Cầu Giấy", NameEn = "Cau Giay Ward" },
                new LocalityWard { Code = "VN-HCM-001", ProvinceCode = "VN-HCM", NameVi = "Phường Bến Nghé", NameEn = "Ben Nghe Ward" },
                new LocalityWard { Code = "VN-HCM-002", ProvinceCode = "VN-HCM", NameVi = "Phường Thảo Điền", NameEn = "Thao Dien Ward" },
                new LocalityWard { Code = "VN-DN-001", ProvinceCode = "VN-DN", NameVi = "Phường Hải Châu", NameEn = "Hai Chau Ward" }
            );
            db.ProviderLocalityMappings.AddRange(
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-HN", WardCode = "VN-HN-001", ExternalProvinceId = "201", ExternalDistrictId = "1482", ExternalWardCode = "1A0101" },
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-HN", WardCode = "VN-HN-002", ExternalProvinceId = "201", ExternalDistrictId = "1485", ExternalWardCode = "1A0601" },
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-HCM", WardCode = "VN-HCM-001", ExternalProvinceId = "202", ExternalDistrictId = "1442", ExternalWardCode = "20101" },
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-HCM", WardCode = "VN-HCM-002", ExternalProvinceId = "202", ExternalDistrictId = "3695", ExternalWardCode = "90737" },
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-DN", WardCode = "VN-DN-001", ExternalProvinceId = "203", ExternalDistrictId = "1526", ExternalWardCode = "40101" }
            );
            await db.SaveChangesAsync();
        }

        // Bootstrap initial Owner ONLY when no Owner exists and bootstrap credentials are configured
        var existingOwners = await userManager.GetUsersInRoleAsync(AppRoles.Owner);
        if (existingOwners.Count == 0)
        {
            var ownerEmail = config["BootstrapOwner:Email"];
            var ownerPassword = config["BootstrapOwner:TemporaryPassword"];
            if (!string.IsNullOrWhiteSpace(ownerEmail) && !string.IsNullOrWhiteSpace(ownerPassword))
            {
                var owner = new ApplicationUser
                {
                    UserName = ownerEmail.Trim(),
                    Email = ownerEmail.Trim(),
                    EmailConfirmed = true,
                    FullName = "Initial Store Owner",
                    PreferredLanguage = "vi",
                    IsActive = true,
                    OnboardingCompleted = false
                };
                var res = await userManager.CreateAsync(owner, ownerPassword);
                if (!res.Succeeded)
                {
                    throw new InvalidOperationException($"BootstrapOwner creation failed: {string.Join(", ", res.Errors.Select(e => e.Description))}");
                }
                await userManager.AddToRoleAsync(owner, AppRoles.Owner);
            }
        }
    }
}
