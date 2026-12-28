using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Data;

/// <summary>
/// Reproducible development-only seed data (hard-blocked in Production by ProductionSafetyGuard).
/// </summary>
public static class DevelopmentDataSeeder
{
    public const string OwnerEmail = "owner@decorex.local";
    public const string SellerEmail = "seller@decorex.local";
    public const string Customer1Email = "customer1@decorex.local";
    public const string Customer2Email = "customer2@decorex.local";
    public const string DevPassword = "DevPassword@123";

    public static async Task SeedAsync(IServiceProvider services, IHostEnvironment env, IConfiguration config)
    {
        if (env.IsProduction() || !config.GetValue("DevSeed:Enabled", true))
        {
            return;
        }

        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        await db.Database.MigrateAsync();

        // 1. Roles
        foreach (var role in new[] { AppRoles.Owner, AppRoles.Seller, AppRoles.Customer })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        // 2. Development Accounts
        var owner = await EnsureUserAsync(userManager, OwnerEmail, "Owner Admin (Dev)", AppRoles.Owner, "vi", true);
        var seller = await EnsureUserAsync(userManager, SellerEmail, "Handmade Wool Seller (Dev)", AppRoles.Seller, "vi", true);
        if (!seller.CanManageProviderIntegrations)
        {
            seller.CanManageProviderIntegrations = true;
            await userManager.UpdateAsync(seller);
        }
        var customer1 = await EnsureUserAsync(userManager, Customer1Email, "Nguyen Minh Anh (Dev)", AppRoles.Customer, "vi", true);
        var customer2 = await EnsureUserAsync(userManager, Customer2Email, "Tran Gia Bao (Dev)", AppRoles.Customer, "en", true);

        // 3. Official 34-province / 3,321-ward Vietnam Locality Catalog + explicitly test-only legacy dev aliases (IsOfficial=false)
        await CoreBootstrapSeeder.SyncVietnamLocalitiesAsync(db);
        await EnsureLegacyDevLocalityAliasesAsync(db);
        await CoreBootstrapSeeder.EnsureBaselinePoliciesAsync(db);

        // 4. Store Settings
        if (!await db.StoreSettings.AnyAsync())
        {
            db.StoreSettings.Add(new StoreSettings
            {
                Id = 1,
                StoreNameVi = "Tiệm Len Thủ Công (Dev)",
                StoreNameEn = "Handmade Wool Studio (Dev)",
                ContactPhone = "0900000001",
                ContactEmail = SellerEmail,
                PickupAddressLine = "12 Hàng Bông",
                PickupProvinceCode = "VN-HN",
                PickupWardCode = "VN-HN-001",
                IsStorePaused = false,
                CodEnabled = true,
                MaxCodAmountVnd = 2_000_000,
                DefaultCatalogDepositPercent = 0,
                MadeToOrderDepositPercent = 30,
                CustomOrderDepositPercent = 50,
                PaymentHoldMinutes = 15,
                GlobalBackorderCapacityLimit = 25,
                ManualAlternateCarrierEnabled = false,
                LoyaltyProgramEnabled = true,
                FreeAiAssistantEnabled = true,
                SellerOnboardingCompleted = true,
                PaymentProviderMode = "LocalSimulation",
                PaymentProviderVerified = true,
                ShippingProviderMode = "LocalSimulation",
                ShippingProviderVerified = true,
                EmailProviderMode = "LocalSimulation",
                AiProviderMode = "LocalSimulation",
                UpdatedByUserId = seller.Id
            });
            await db.SaveChangesAsync();
        }

        // 5. Customer Addresses
        if (!await db.CustomerAddresses.AnyAsync())
        {
            db.CustomerAddresses.AddRange(
                new CustomerAddress
                {
                    CustomerId = customer1.Id,
                    RecipientName = "Nguyen Minh Anh",
                    PhoneNumber = "0911111111",
                    ProvinceCode = "VN-HN",
                    WardCode = "VN-HN-002",
                    StreetLine = "88 Xuân Thủy",
                    IsDefault = true
                },
                new CustomerAddress
                {
                    CustomerId = customer2.Id,
                    RecipientName = "Tran Gia Bao",
                    PhoneNumber = "0922222222",
                    ProvinceCode = "VN-HCM",
                    WardCode = "VN-HCM-001",
                    StreetLine = "45 Lê Lợi",
                    IsDefault = true
                }
            );
            await db.SaveChangesAsync();
        }

        // 6. Categories, Occasions, Packing Profiles, Products & Variants
        if (!await db.Products.AnyAsync())
        {
            var catBouquet = new Category { Slug = "wool-bouquets", NameVi = "Hoa Len Thủ Công", NameEn = "Handmade Wool Bouquets" };
            var catPlush = new Category { Slug = "amigurumi-plush", NameVi = "Thú Bông Len Móc", NameEn = "Amigurumi Plushies" };
            var catDecor = new Category { Slug = "home-decor", NameVi = "Trang Trí Len", NameEn = "Wool Home Decor" };
            db.Categories.AddRange(catBouquet, catPlush, catDecor);

            var occGrad = new Occasion { Slug = "graduation", NameVi = "Tốt Nghiệp", NameEn = "Graduation", DisplayOrder = 1 };
            var occBday = new Occasion { Slug = "birthday", NameVi = "Sinh Nhật", NameEn = "Birthday", DisplayOrder = 2 };
            var occVal = new Occasion { Slug = "valentine", NameVi = "Lễ Tình Nhân", NameEn = "Valentine", DisplayOrder = 3 };
            db.Occasions.AddRange(occGrad, occBday, occVal);

            var recPartner = new RecipientGroup { Slug = "partner", NameVi = "Người Yêu", NameEn = "Partner", DisplayOrder = 1 };
            var recFriend = new RecipientGroup { Slug = "friend", NameVi = "Bạn Bè", NameEn = "Friend", DisplayOrder = 2 };
            var recFamily = new RecipientGroup { Slug = "family", NameVi = "Gia Đình", NameEn = "Family", DisplayOrder = 3 };
            db.RecipientGroups.AddRange(recPartner, recFriend, recFamily);

            var packSmall = new PackingProfile { Name = "Small Box 350g", WeightGrams = 350, LengthCm = 20, WidthCm = 15, HeightCm = 10, CanShareParcel = true };
            var packMedium = new PackingProfile { Name = "Bouquet Box 650g", WeightGrams = 650, LengthCm = 35, WidthCm = 22, HeightCm = 15, CanShareParcel = true };
            db.PackingProfiles.AddRange(packSmall, packMedium);

            var p1 = new Product
            {
                Slug = "sunflower-crochet-bouquet",
                NameVi = "Bó Hoa Hướng Dương Len Móc",
                NameEn = "Handmade Crochet Sunflower Bouquet",
                DescriptionVi = "Hoa hướng dương móc thủ công từ len milk cotton 125g, bền màu theo năm tháng.",
                DescriptionEn = "Hand-crocheted sunflower bouquet made with soft milk cotton yarn.",
                NormalizedSearchText = Decorex.Api.Shared.TextNormalizer.NormalizeSearch("Bó Hoa Hướng Dương Len Móc Handmade Crochet Sunflower Bouquet sunflower-crochet-bouquet"),
                Category = catBouquet,
                Occasion = occGrad,
                Kind = ProductKind.Stocked,
                IsPublished = true,
                PrimaryImageUrl = "/media/public/sunflower-bouquet.webp",
                ProductOccasions = { new ProductOccasion { Occasion = occGrad }, new ProductOccasion { Occasion = occBday } },
                ProductRecipients = { new ProductRecipient { RecipientGroup = recFriend }, new ProductRecipient { RecipientGroup = recFamily } },
                Variants =
                {
                    new ProductVariant { Sku = "SUN-03", NameVi = "Bó 3 bông", NameEn = "3-Stem Bouquet", ColorCode = "yellow", ColorNameVi = "Vàng", ColorNameEn = "Yellow", SizeCode = "M", SizeNameVi = "Vừa", SizeNameEn = "Medium", PriceVnd = 280_000, OnHandQty = 50, AllowBackorder = true, BackorderCapacityLimit = 10, EstimatedLeadTimeDays = 3, PackingProfile = packMedium },
                    new ProductVariant { Sku = "SUN-05", NameVi = "Bó 5 bông", NameEn = "5-Stem Bouquet", ColorCode = "yellow", ColorNameVi = "Vàng", ColorNameEn = "Yellow", SizeCode = "L", SizeNameVi = "Lớn", SizeNameEn = "Large", PriceVnd = 420_000, OnHandQty = 30, AllowBackorder = true, BackorderCapacityLimit = 8, EstimatedLeadTimeDays = 4, PackingProfile = packMedium }
                }
            };

            var p2 = new Product
            {
                Slug = "pastel-bunny-amigurumi",
                NameVi = "Thỏ Len Pastel Móc Tay",
                NameEn = "Pastel Crochet Bunny Plush",
                DescriptionVi = "Thú bông len móc an toàn cho quà tặng sinh nhật, nhận móc theo đơn khi hết hàng sẵn.",
                DescriptionEn = "Soft handmade crochet bunny plush, available for made-to-order when stocked units sell out.",
                NormalizedSearchText = Decorex.Api.Shared.TextNormalizer.NormalizeSearch("Thỏ Len Pastel Móc Tay Pastel Crochet Bunny Plush pastel-bunny-amigurumi"),
                Category = catPlush,
                Occasion = occBday,
                Kind = ProductKind.Backorderable,
                IsPublished = true,
                PrimaryImageUrl = "/media/public/pastel-bunny.webp",
                ProductOccasions = { new ProductOccasion { Occasion = occBday } },
                ProductRecipients = { new ProductRecipient { RecipientGroup = recFriend }, new ProductRecipient { RecipientGroup = recPartner } },
                Variants =
                {
                    new ProductVariant { Sku = "BUN-CRM-M", NameVi = "Màu Kem 22cm (Đặt làm)", NameEn = "Cream 22cm (Made to Order)", ColorCode = "cream", ColorNameVi = "Kem", ColorNameEn = "Cream", SizeCode = "M", SizeNameVi = "22cm", SizeNameEn = "22cm", PriceVnd = 350_000, OnHandQty = 0, AllowBackorder = true, BackorderCapacityLimit = 6, EstimatedLeadTimeDays = 5, PackingProfile = packSmall }
                }
            };

            var p3 = new Product
            {
                Slug = "rose-tulip-valentine-set",
                NameVi = "Set Hoa Hồng & Tulip Len",
                NameEn = "Crochet Rose & Tulip Gift Set",
                DescriptionVi = "Kết hợp hoa hồng đỏ và tulip pastel kèm thiệp viết tay.",
                DescriptionEn = "Crochet red rose and pastel tulip set with handwritten card.",
                NormalizedSearchText = Decorex.Api.Shared.TextNormalizer.NormalizeSearch("Set Hoa Hồng & Tulip Len Crochet Rose & Tulip Gift Set rose-tulip-valentine-set"),
                Category = catBouquet,
                Occasion = occVal,
                Kind = ProductKind.Stocked,
                IsPublished = true,
                PrimaryImageUrl = "/media/public/rose-tulip.webp",
                ProductOccasions = { new ProductOccasion { Occasion = occVal } },
                ProductRecipients = { new ProductRecipient { RecipientGroup = recPartner } },
                Variants =
                {
                    new ProductVariant { Sku = "ROS-TUL-01", NameVi = "Set Tiêu Chuẩn", NameEn = "Standard Set", ColorCode = "red", ColorNameVi = "Đỏ", ColorNameEn = "Red", SizeCode = "S", SizeNameVi = "Nhỏ", SizeNameEn = "Small", PriceVnd = 320_000, OnHandQty = 2, AllowBackorder = false, BackorderCapacityLimit = 0, EstimatedLeadTimeDays = 2, LowStockThreshold = 3, PackingProfile = packMedium }
                }
            };

            var p4 = new Product
            {
                Slug = "custom-pet-portrait-crochet",
                NameVi = "Đặt Móc Thú Cưng Theo Ảnh Riêng",
                NameEn = "Custom Pet Portrait Amigurumi",
                DescriptionVi = "Thiết kế riêng theo ảnh thú cưng của bạn. Duyệt mẫu và báo giá riêng tư theo tài khoản.",
                DescriptionEn = "Bespoke crochet figurine based on your pet's photo with private design approval.",
                NormalizedSearchText = Decorex.Api.Shared.TextNormalizer.NormalizeSearch("Đặt Móc Thú Cưng Theo Ảnh Riêng Custom Pet Portrait Amigurumi custom-pet-portrait-crochet"),
                Category = catDecor,
                Occasion = occBday,
                Kind = ProductKind.CustomTemplate,
                IsPublished = true,
                PrimaryImageUrl = "/media/public/custom-pet.webp",
                ProductOccasions = { new ProductOccasion { Occasion = occBday } },
                ProductRecipients = { new ProductRecipient { RecipientGroup = recFamily } },
                Variants =
                {
                    new ProductVariant { Sku = "CUS-PET-BASE", NameVi = "Khởi điểm thiết kế riêng", NameEn = "Custom Design Starting Tier", PriceVnd = 600_000, OnHandQty = 0, AllowBackorder = false, BackorderCapacityLimit = 0, EstimatedLeadTimeDays = 10, PackingProfile = packSmall }
                }
            };

            db.Products.AddRange(p1, p2, p3, p4);
            await db.SaveChangesAsync();
        }

        // 7. Membership Tier Rules & Vouchers
        if (!await db.MembershipTierRules.AnyAsync())
        {
            db.MembershipTierRules.AddRange(
                new MembershipTierRule { Code = "BRONZE", NameVi = "Thành viên Đồng", NameEn = "Bronze", MinMonthlySpendVnd = 0, DisplayOrder = 1 },
                new MembershipTierRule { Code = "SILVER", NameVi = "Thành viên Bạc", NameEn = "Silver", MinMonthlySpendVnd = 1_000_000, DisplayOrder = 2 },
                new MembershipTierRule { Code = "GOLD", NameVi = "Thành viên Vàng", NameEn = "Gold", MinMonthlySpendVnd = 3_000_000, DisplayOrder = 3 },
                new MembershipTierRule { Code = "PLATINUM", NameVi = "Thành viên Bạch Kim", NameEn = "Platinum", MinMonthlySpendVnd = 7_000_000, DisplayOrder = 4 }
            );
        }

        if (!await db.Vouchers.AnyAsync())
        {
            db.Vouchers.AddRange(
                new Voucher
                {
                    Code = "WELCOME30K",
                    TitleVi = "Giảm 30.000đ đơn từ 250.000đ",
                    TitleEn = "30,000 VND off orders from 250,000 VND",
                    DiscountType = VoucherDiscountType.FixedVnd,
                    DiscountValue = 30_000,
                    MinOrderSubtotalVnd = 250_000,
                    UsageLimit = 500,
                    IsActive = true,
                    StartsAtUtc = DateTimeOffset.UtcNow.AddDays(-1),
                    ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(90)
                },
                new Voucher
                {
                    Code = "WOOL10",
                    TitleVi = "Giảm 10% tối đa 80.000đ",
                    TitleEn = "10% off up to 80,000 VND",
                    DiscountType = VoucherDiscountType.Percentage,
                    DiscountValue = 10,
                    MaxDiscountVnd = 80_000,
                    MinOrderSubtotalVnd = 300_000,
                    UsageLimit = 200,
                    IsActive = true,
                    StartsAtUtc = DateTimeOffset.UtcNow.AddDays(-1),
                    ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(90)
                }
            );
        }

        // 8. CMS Blocks & Policy Documents
        if (!await db.CmsBlocks.AnyAsync())
        {
            db.CmsBlocks.AddRange(
                new CmsBlock
                {
                    Key = "home.hero",
                    TitleVi = "Quà Tặng Len Móc Thủ Công Tỉ Mỉ",
                    TitleEn = "Handcrafted Wool & Crochet Gifts",
                    BodyVi = "Chọn quà theo dịp: Tốt nghiệp, Sinh nhật, Lễ tình nhân hoặc đặt thiết kế riêng.",
                    BodyEn = "Shop by occasion: Graduation, Birthday, Valentine, or commission a custom piece.",
                    IsPublished = true,
                    UpdatedByUserId = seller.Id
                },
                new CmsBlock
                {
                    Key = "home.craft-story",
                    TitleVi = "Từng Mũi Móc Bằng Tay",
                    TitleEn = "Every Stitch Made by Hand",
                    BodyVi = "Sản phẩm được hoàn thiện thủ công tại Việt Nam với chất liệu len mềm mịn.",
                    BodyEn = "Hand-finished in Vietnam with soft cotton wool yarn.",
                    IsPublished = true,
                    UpdatedByUserId = seller.Id
                }
            );
        }

        if (!await db.PolicyDocuments.AnyAsync())
        {
            var returnPolicy = new PolicyDocument
            {
                Slug = "return-and-refund",
                AuthorityScope = PolicyAuthorityScope.SellerCommercial,
                CurrentVersionNumber = 1,
                Versions =
                {
                    new PolicyVersion
                    {
                        VersionNumber = 1,
                        TitleVi = "Chính Sách Đổi Trả & Hoàn Tiền",
                        TitleEn = "Return & Refund Policy",
                        ContentVi = "Hỗ trợ kiểm tra hàng khi nhận. Hàng thiết kế riêng được duyệt mẫu trước khi giao.",
                        ContentEn = "Inspection supported on delivery. Custom items require customer proof approval before dispatch.",
                        IsPublished = true,
                        EditedByUserId = seller.Id,
                        EditedByRole = AppRoles.Seller
                    }
                }
            };

            var privacyPolicy = new PolicyDocument
            {
                Slug = "privacy-policy",
                AuthorityScope = PolicyAuthorityScope.OwnerLegal,
                CurrentVersionNumber = 1,
                Versions =
                {
                    new PolicyVersion
                    {
                        VersionNumber = 1,
                        TitleVi = "Chính Sách Bảo Mật Thông Tin",
                        TitleEn = "Privacy Policy",
                        ContentVi = "Ảnh thiết kế riêng chỉ hiển thị riêng tư trong tài khoản khách hàng trừ khi có đồng ý thương mại hóa riêng.",
                        ContentEn = "Custom design photos remain strictly private to the customer's account unless separate commercialization consent is granted.",
                        IsPublished = true,
                        EditedByUserId = owner.Id,
                        EditedByRole = AppRoles.Owner
                    }
                }
            };

            db.PolicyDocuments.AddRange(returnPolicy, privacyPolicy);
        }

        // 9. Sample Custom Design Request & Notifications
        if (!await db.CustomDesignRequests.AnyAsync())
        {
            var customReq = new CustomDesignRequest
            {
                CustomerId = customer1.Id,
                Title = "Móc bé mèo mướp đội mũ tốt nghiệp",
                BriefDescription = "Kích thước khoảng 18cm, đội mũ cử nhân đen, cầm cuộn bằng đỏ.",
                TargetBudgetVnd = 650_000,
                DesiredDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14)),
                Status = CustomRequestStatus.InDiscussion,
                Messages =
                {
                    new CustomDesignMessage
                    {
                        SenderUserId = customer1.Id,
                        SenderRole = AppRoles.Customer,
                        Body = "Chào shop, mình muốn đặt móc bé mèo mướp làm quà tốt nghiệp."
                    },
                    new CustomDesignMessage
                    {
                        SenderUserId = seller.Id,
                        SenderRole = AppRoles.Seller,
                        Body = "Shop đã nhận yêu cầu! Mình sẽ gửi bản phác thảo màu len trong hôm nay nhé."
                    }
                }
            };
            db.CustomDesignRequests.Add(customReq);
        }

        if (!await db.Notifications.AnyAsync())
        {
            db.Notifications.AddRange(
                new Notification
                {
                    RecipientUserId = customer1.Id,
                    Category = "CustomDesign",
                    TitleVi = "Shop đã phản hồi yêu cầu thiết kế riêng",
                    TitleEn = "Seller replied to your custom design request",
                    BodyVi = "Xem tin nhắn mới trong mục Yêu cầu thiết kế riêng của bạn.",
                    BodyEn = "Check the new message in your Custom Design Request thread.",
                    ActionUrl = "/account/custom-requests"
                },
                new Notification
                {
                    RecipientUserId = seller.Id,
                    Category = "Inventory",
                    TitleVi = "Cảnh báo sắp hết hàng: ROS-TUL-01",
                    TitleEn = "Low stock alert: ROS-TUL-01",
                    BodyVi = "Set Hoa Hồng & Tulip Len chỉ còn 2 sản phẩm sẵn kho.",
                    BodyEn = "Crochet Rose & Tulip Gift Set has only 2 stocked units remaining.",
                    ActionUrl = "/seller/inventory"
                }
            );
        }

        await db.SaveChangesAsync();
    }

    private static async Task<ApplicationUser> EnsureUserAsync(
        UserManager<ApplicationUser> userManager,
        string email,
        string fullName,
        string role,
        string language,
        bool onboardingCompleted)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FullName = fullName,
                PreferredLanguage = language,
                IsActive = true,
                OnboardingCompleted = onboardingCompleted
            };
            var created = await userManager.CreateAsync(user, DevPassword);
            if (!created.Succeeded)
            {
                throw new InvalidOperationException($"Failed to seed {email}: {string.Join(", ", created.Errors.Select(e => e.Description))}");
            }
        }

        if (!await userManager.IsInRoleAsync(user, role))
        {
            await userManager.AddToRoleAsync(user, role);
        }

        return user;
    }

    /// <summary>
    /// Explicitly test/dev-only legacy synthetic locality aliases (VN-HN / VN-HCM / VN-DN) marked IsOfficial=false.
    /// Never runs in Production; preserves legacy dev fixtures & historical snapshots without fabricating GHN mappings for official 3,321 wards.
    /// </summary>
    private static async Task EnsureLegacyDevLocalityAliasesAsync(AppDbContext db)
    {
        var legacyProvinces = new[]
        {
            ("VN-HN", "Thành phố Hà Nội (Dev Alias)", "Ha Noi City (Dev Alias)"),
            ("VN-HCM", "Thành phố Hồ Chí Minh (Dev Alias)", "Ho Chi Minh City (Dev Alias)"),
            ("VN-DN", "Thành phố Đà Nẵng (Dev Alias)", "Da Nang City (Dev Alias)")
        };

        foreach (var (code, vi, en) in legacyProvinces)
        {
            if (!await db.LocalityProvinces.AnyAsync(p => p.Code == code))
            {
                db.LocalityProvinces.Add(new LocalityProvince
                {
                    Code = code, NameVi = vi, NameEn = en, UnitType = "DevAlias",
                    NormalizedName = Decorex.Api.Shared.TextNormalizer.NormalizeSearch($"{vi} {en} {code}"),
                    IsOfficial = false, IsActive = true, CatalogVersion = 1
                });
            }
        }
        await db.SaveChangesAsync();

        var legacyWards = new[]
        {
            ("VN-HN-001", "VN-HN", "Phường Hoàn Kiếm (Dev Alias)", "Hoan Kiem Ward (Dev Alias)"),
            ("VN-HN-002", "VN-HN", "Phường Cầu Giấy (Dev Alias)", "Cau Giay Ward (Dev Alias)"),
            ("VN-HCM-001", "VN-HCM", "Phường Bến Nghé (Dev Alias)", "Ben Nghe Ward (Dev Alias)"),
            ("VN-HCM-002", "VN-HCM", "Phường Thảo Điền (Dev Alias)", "Thao Dien Ward (Dev Alias)"),
            ("VN-DN-001", "VN-DN", "Phường Hải Châu (Dev Alias)", "Hai Chau Ward (Dev Alias)")
        };

        foreach (var (wCode, pCode, vi, en) in legacyWards)
        {
            if (!await db.LocalityWards.AnyAsync(w => w.Code == wCode))
            {
                db.LocalityWards.Add(new LocalityWard
                {
                    Code = wCode, ProvinceCode = pCode, NameVi = vi, NameEn = en, UnitType = "DevAlias",
                    NormalizedName = Decorex.Api.Shared.TextNormalizer.NormalizeSearch($"{vi} {en} {wCode}"),
                    IsOfficial = false, IsActive = true, CatalogVersion = 1
                });
            }
        }

        if (!await db.ProviderLocalityMappings.AnyAsync())
        {
            db.ProviderLocalityMappings.AddRange(
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-HN", WardCode = "VN-HN-001", ExternalProvinceId = "201", ExternalDistrictId = "1482", ExternalWardCode = "1A0101" },
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-HN", WardCode = "VN-HN-002", ExternalProvinceId = "201", ExternalDistrictId = "1485", ExternalWardCode = "1A0601" },
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-HCM", WardCode = "VN-HCM-001", ExternalProvinceId = "202", ExternalDistrictId = "1442", ExternalWardCode = "20101" },
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-HCM", WardCode = "VN-HCM-002", ExternalProvinceId = "202", ExternalDistrictId = "3695", ExternalWardCode = "90737" },
                new ProviderLocalityMapping { ProviderName = "GHN", ProvinceCode = "VN-DN", WardCode = "VN-DN-001", ExternalProvinceId = "203", ExternalDistrictId = "1526", ExternalWardCode = "40101" }
            );
        }

        await db.SaveChangesAsync();
    }
}
