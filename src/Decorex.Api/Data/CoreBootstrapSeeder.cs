using System.Security.Cryptography;
using System.Text;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Data;

/// <summary>
/// Always-safe bootstrap seeder for fresh installations (including Empty Store & Production):
/// - Applies pending EF Core migrations
/// - Ensures Identity roles (Owner, Seller, Customer)
/// - Imports authoritative Vietnam two-tier 34-province / 3,321-ward official catalog (ZERO fake GHN mappings!)
/// - Seeds sample registration policies ONLY in non-Production (Production fails closed until Owner publishes real policies!)
/// - Bootstraps the initial Owner account ONLY if zero Owners exist
/// NEVER seeds sample products, categories, occasions, packing profiles, commercial settings, or transactions.
/// </summary>
public static class CoreBootstrapSeeder
{
    private static readonly SemaphoreSlim BootstrapLock = new(1, 1);

    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config)
    {
        await BootstrapLock.WaitAsync();
        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var env = scope.ServiceProvider.GetRequiredService<IHostEnvironment>();

            await db.Database.MigrateAsync();

            foreach (var role in new[] { AppRoles.Owner, AppRoles.Seller, AppRoles.Customer })
            {
                if (!await roleManager.RoleExistsAsync(role))
                {
                    await roleManager.CreateAsync(new IdentityRole(role));
                }
            }

            await SyncVietnamLocalitiesAsync(db);

            // In Production, NEVER seed demo/placeholder legal policies — registration fails closed until Owner publishes real policies!
            if (!env.IsProduction())
            {
                await EnsureBaselinePoliciesAsync(db);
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
        finally
        {
            BootstrapLock.Release();
        }
    }

    public static async Task SyncVietnamLocalitiesAsync(AppDbContext db)
    {
        var official = VietnamLocalityDataset.LoadOfficial();
        var expectedChecksum = official.RecordsSha256;
        var meta = await db.LocalityCatalogMeta.FirstOrDefaultAsync();
        if (meta is not null
            && meta.ChecksumSha256 == expectedChecksum
            && meta.ProvinceCount == VietnamLocalityDataset.ExpectedProvinceCount
            && meta.WardCount == VietnamLocalityDataset.ExpectedWardCount
            && await db.LocalityProvinces.CountAsync(p => p.IsOfficial) == VietnamLocalityDataset.ExpectedProvinceCount
            && await db.LocalityWards.CountAsync(w => w.IsOfficial) == VietnamLocalityDataset.ExpectedWardCount)
        {
            return;
        }

        // Preserve any historical/legacy non-official rows; upsert all 34 official provinces & 3,321 official wards
        var existingProvinces = await db.LocalityProvinces.ToDictionaryAsync(p => p.Code);
        foreach (var p in official.Data.Provinces)
        {
            var nameEn = TextNormalizer.NormalizeSearch(p.NameVi);
            var normalized = TextNormalizer.NormalizeSearch($"{p.NameVi} {p.Code}");
            if (!existingProvinces.TryGetValue(p.Code, out var entity))
            {
                db.LocalityProvinces.Add(new LocalityProvince
                {
                    Code = p.Code,
                    NameVi = p.NameVi,
                    NameEn = p.NameVi,
                    UnitType = p.Type,
                    NormalizedName = normalized,
                    IsOfficial = true,
                    IsActive = true,
                    CatalogVersion = 2
                });
            }
            else
            {
                entity.NameVi = p.NameVi;
                entity.UnitType = p.Type;
                entity.NormalizedName = normalized;
                entity.IsOfficial = true;
                entity.IsActive = true;
                entity.CatalogVersion = 2;
            }
        }
        await db.SaveChangesAsync();

        var existingWards = await db.LocalityWards.ToDictionaryAsync(w => w.Code);
        var toAddWards = new List<LocalityWard>(official.Data.Wards.Count);
        foreach (var w in official.Data.Wards)
        {
            var normalized = TextNormalizer.NormalizeSearch($"{w.NameVi} {w.Code}");
            if (!existingWards.TryGetValue(w.Code, out var entity))
            {
                toAddWards.Add(new LocalityWard
                {
                    Code = w.Code,
                    ProvinceCode = w.ProvinceCode,
                    NameVi = w.NameVi,
                    NameEn = w.NameVi,
                    UnitType = w.Type,
                    NormalizedName = normalized,
                    IsOfficial = true,
                    IsActive = true,
                    CatalogVersion = 2
                });
            }
            else
            {
                entity.ProvinceCode = w.ProvinceCode;
                entity.NameVi = w.NameVi;
                entity.UnitType = w.Type;
                entity.NormalizedName = normalized;
                entity.IsOfficial = true;
                entity.IsActive = true;
                entity.CatalogVersion = 2;
            }
        }

        if (toAddWards.Count > 0)
        {
            db.LocalityWards.AddRange(toAddWards);
        }

        if (meta is null)
        {
            db.LocalityCatalogMeta.Add(new LocalityCatalogMeta
            {
                Id = 1,
                Version = VietnamLocalityDataset.DatasetVersion,
                SourceName = official.SourceStatement,
                ChecksumSha256 = expectedChecksum,
                ProvinceCount = official.Data.Provinces.Count,
                WardCount = official.Data.Wards.Count,
                ImportedAtUtc = DateTimeOffset.UtcNow
            });
        }
        else
        {
            meta.Version = VietnamLocalityDataset.DatasetVersion;
            meta.SourceName = official.SourceStatement;
            meta.ChecksumSha256 = expectedChecksum;
            meta.ProvinceCount = official.Data.Provinces.Count;
            meta.WardCount = official.Data.Wards.Count;
            meta.ImportedAtUtc = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync();
    }

    public static async Task EnsureBaselinePoliciesAsync(AppDbContext db)
    {
        var baselines = new[]
        {
            (
                Slug: "terms-of-service",
                Scope: PolicyAuthorityScope.OwnerLegal,
                RequiredForRegistration: true,
                TitleVi: "Điều Khoản Sử Dụng",
                TitleEn: "Terms of Service",
                ContentVi: "Bằng việc đăng ký tài khoản tại Decorex, bạn đồng ý tuân thủ quy định mua hàng, đặt cọc, đổi trả và sử dụng dịch vụ thiết kế riêng.",
                ContentEn: "By registering an account on Decorex, you agree to our purchasing, deposit, return, and custom design terms."
            ),
            (
                Slug: "privacy-policy",
                Scope: PolicyAuthorityScope.OwnerLegal,
                RequiredForRegistration: true,
                TitleVi: "Chính Sách Bảo Mật Thông Tin",
                TitleEn: "Privacy Policy",
                ContentVi: "Ảnh thiết kế riêng chỉ hiển thị riêng tư trong tài khoản khách hàng trừ khi có đồng ý thương mại hóa riêng. Bảng xếp hạng chỉ công khai khi bạn chủ động đồng ý.",
                ContentEn: "Custom design photos remain strictly private unless separate commercialization consent is granted. Leaderboard display is strictly opt-in."
            ),
            (
                Slug: "return-and-refund",
                Scope: PolicyAuthorityScope.SellerCommercial,
                RequiredForRegistration: false,
                TitleVi: "Chính Sách Đổi Trả & Hoàn Tiền",
                TitleEn: "Return & Refund Policy",
                ContentVi: "Hỗ trợ kiểm tra hàng khi nhận. Hàng thiết kế riêng được duyệt mẫu trước khi giao. Tiệm chịu phí vận chuyển khi lỗi từ phía Tiệm.",
                ContentEn: "Inspection supported on delivery. Custom items require customer proof approval before dispatch. Seller covers shipping fees for Seller-fault returns/exchanges."
            )
        };

        var existingSlugs = await db.PolicyDocuments.ToDictionaryAsync(d => d.Slug);
        var changed = false;

        foreach (var b in baselines)
        {
            if (!existingSlugs.TryGetValue(b.Slug, out var doc))
            {
                var hash = ComputePolicyHash(b.TitleVi, b.TitleEn, b.ContentVi, b.ContentEn);
                db.PolicyDocuments.Add(new PolicyDocument
                {
                    Slug = b.Slug,
                    AuthorityScope = b.Scope,
                    CurrentVersionNumber = 1,
                    PublishedVersionNumber = 1,
                    RequiredForRegistration = b.RequiredForRegistration,
                    Versions =
                    {
                        new PolicyVersion
                        {
                            VersionNumber = 1,
                            TitleVi = b.TitleVi,
                            TitleEn = b.TitleEn,
                            ContentVi = b.ContentVi,
                            ContentEn = b.ContentEn,
                            ContentHashSha256 = hash,
                            IsPublished = true,
                            EditedByUserId = "system-bootstrap",
                            EditedByRole = b.Scope == PolicyAuthorityScope.OwnerLegal ? AppRoles.Owner : AppRoles.Seller
                        }
                    }
                });
                changed = true;
            }
            else if (doc.RequiredForRegistration != b.RequiredForRegistration)
            {
                doc.RequiredForRegistration = b.RequiredForRegistration;
                changed = true;
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync();
        }
    }

    public static string ComputePolicyHash(string titleVi, string titleEn, string contentVi, string contentEn)
    {
        var payload = $"{titleVi}\n{titleEn}\n{contentVi}\n{contentEn}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant();
    }
}
