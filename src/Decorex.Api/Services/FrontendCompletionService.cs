using Microsoft.AspNetCore.DataProtection;
using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Shared.Hubs;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed class FrontendCompletionService
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IEmailSender _email;
    private readonly IPaymentProvider _paymentProvider;
    private readonly IShippingProvider _shippingProvider;
    private readonly IAiProvider _aiProvider;
    private readonly IHostEnvironment _env;
    private readonly IHubContext<CommerceHub> _hub;
    private readonly LoyaltyLeaderboardService _loyalty;
    private readonly ActiveHubConnectionRegistry _hubRegistry;
    private readonly IDataProtector _passwordResetProtector;
    private readonly CheckoutPaymentShippingService _checkout;
    private readonly IConfiguration _configuration;

    public FrontendCompletionService(
        AppDbContext db,
        UserManager<ApplicationUser> userManager,
        IEmailSender email,
        IPaymentProvider paymentProvider,
        IShippingProvider shippingProvider,
        IAiProvider aiProvider,
        IHostEnvironment env,
        IHubContext<CommerceHub> hub,
        LoyaltyLeaderboardService loyalty, ActiveHubConnectionRegistry hubRegistry, IDataProtectionProvider dataProtection, CheckoutPaymentShippingService checkout, IConfiguration configuration)
    {
        _db = db;
        _checkout = checkout;
        _configuration = configuration;
        _userManager = userManager;
        _email = email;
        _paymentProvider = paymentProvider;
        _shippingProvider = shippingProvider;
        _aiProvider = aiProvider;
        _env = env;
        _hub = hub;
        _loyalty = loyalty;
        _hubRegistry = hubRegistry;
        _passwordResetProtector = dataProtection.CreateProtector(PasswordResetDeliveryPayload.ProtectorPurpose);
    }

    // --- 1. Password Recovery (FR-01) ---
    public async Task<ForgotPasswordResponse> ForgotPasswordAsync(ForgotPasswordRequest req, CancellationToken ct)
    {
        var user = await _userManager.FindByEmailAsync(req.Email.Trim());
        if (user is null || !user.IsActive)
        {
            // Never leak whether an email exists
            return new ForgotPasswordResponse(true, null);
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        _db.OutboxMessages.Add(new OutboxMessage { EventType = "PasswordResetChallenge", RecipientUserId = user.Id, RecipientEmail = user.Email,
            Subject = "Password reset - Decorex", DedupeKey = $"password-reset:{Guid.NewGuid():N}",
            PayloadJson = JsonSerializer.Serialize(new PasswordResetDeliveryPayload(_passwordResetProtector.Protect(token))) });
        await _db.SaveChangesAsync(ct);
        return new ForgotPasswordResponse(true, (_env.IsDevelopment() && _email.IsSimulated) ? token : null);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var user = await _userManager.FindByEmailAsync(req.Email.Trim())
            ?? throw new DomainException("INVALID_RESET_TOKEN", "Invalid password reset request.");
        // Same security lock as the numeric OTP flow: a legacy token cannot race an OTP-completed password reset.
        var lockKey = BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"security:{user.Id}")), 0);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({lockKey});", ct);
        await _db.Entry(user).ReloadAsync(ct);
        if (!user.IsActive || !string.Equals(user.Email, req.Email.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new DomainException("INVALID_RESET_TOKEN", "Invalid password reset request.", StatusCodes.Status400BadRequest);
        var result = await _userManager.ResetPasswordAsync(user, req.ResetToken, req.NewPassword);
        if (!result.Succeeded)
        {
            throw new DomainException("PASSWORD_RESET_FAILED", string.Join("; ", result.Errors.Select(e => e.Description)));
        }
        await _userManager.UpdateSecurityStampAsync(user);
        var activeSessions = await _db.UserSessions.Where(session => session.UserId == user.Id && !session.IsRevoked).ToListAsync(ct);
        foreach (var session in activeSessions) { session.IsRevoked = true; session.RevokedAtUtc = DateTimeOffset.UtcNow; }
        await CommerceNotifications.ToAccountAsync(_db, user.Id, null, "N02", Guid.NewGuid().ToString(), "AccountSecurity", user.Id,
            "/account/security", "Mật khẩu tài khoản đã được đặt lại", "Account password reset", CommerceNotifications.EmailMode.Essential, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        _hubRegistry.AbortUser(user.Id);
    }

    // --- 2. Update Customer Address (FR-37) ---
    public async Task<CustomerAddressDto> UpdateCustomerAddressAsync(string customerId, Guid addressId, UpsertCustomerAddressRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var addressLock = $"customer-address:{customerId}";
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({addressLock}, 0));", ct);
        var addr = await _db.CustomerAddresses.FirstOrDefaultAsync(a => a.Id == addressId, ct)
            ?? throw new KeyNotFoundException("Address not found.");
        if (addr.CustomerId != customerId)
            throw new UnauthorizedAccessException("Cannot modify another customer's address.");

        var requireOfficial = _env.IsProduction();
        var ward = await _db.LocalityWards.Include(w => w.Province)
            .FirstOrDefaultAsync(w => w.Code == req.WardCode && w.ProvinceCode == req.ProvinceCode && w.IsActive && w.Province.IsActive && (!requireOfficial || (w.IsOfficial && w.Province.IsOfficial)), ct)
            ?? throw new DomainException("INVALID_LOCALITY", "Selected ward does not exist under the selected province.");

        var makeDefault = req.IsDefault || addr.IsDefault ||
            !await _db.CustomerAddresses.AnyAsync(a => a.CustomerId == customerId && a.Id != addressId && a.IsDefault, ct);
        if (makeDefault)
        {
            var others = await _db.CustomerAddresses.Where(a => a.CustomerId == customerId && a.Id != addressId && a.IsDefault).ToListAsync(ct);
            foreach (var o in others) o.IsDefault = false;
        }

        addr.RecipientName = req.RecipientName.Trim();
        addr.PhoneNumber = req.PhoneNumber.Trim();
        addr.ProvinceCode = req.ProvinceCode;
        addr.WardCode = req.WardCode;
        addr.StreetLine = req.StreetLine.Trim();
        addr.IsDefault = makeDefault;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new CustomerAddressDto(addr.Id, addr.RecipientName, addr.PhoneNumber, addr.ProvinceCode,
            ward.Province.NameVi, addr.WardCode, ward.NameVi, addr.StreetLine, addr.IsDefault);
    }

    // --- 3. Provider Connection Verification (FR-36 / G10: strictly side-effect-free) ---
    public async Task<ProviderConnectionStatusDto> VerifyProviderConnectionsAsync(CancellationToken ct)
    {
        // Local simulation readiness is not a successful live connection test. No fake QR, shipment or provider call.
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var settings = await _db.StoreSettings.FirstOrDefaultAsync(ct);
        var paymentReady = settings is not null && (_paymentProvider.IsSimulated ? !_env.IsProduction() && settings.PaymentProviderMode == "LocalSimulation" : settings.PaymentProviderMode == "SePay" && settings.PaymentProviderVerified && _configuration.GetValue<bool>("LiveProviders:SePayIntegrationVerified"));
        var shippingReady = _shippingProvider is not DisabledShippingAdapter && settings is not null && (_shippingProvider.IsSimulated ? !_env.IsProduction() && settings.ShippingProviderMode == "LocalSimulation" : settings.ShippingProviderMode == "Ghn" && settings.ShippingProviderVerified && _configuration.GetValue<bool>("LiveProviders:GhnIntegrationVerified"));
        if (settings is not null && (settings.PaymentProviderVerified != paymentReady || settings.ShippingProviderVerified != shippingReady))
        {
            settings.PaymentProviderVerified = paymentReady;
            settings.ShippingProviderVerified = shippingReady;
            settings.SettingsVersion++;
            var eventId = $"provider-readiness:{settings.SettingsVersion}";
            foreach (var role in new[] { AppRoles.Owner, AppRoles.Seller })
                await CommerceNotifications.ToRoleAsync(_db, role, "N39", eventId, "StoreSettings", "1",
                    role == AppRoles.Owner ? "/owner/dashboard" : "/seller/settings/integrations", "Trạng thái tích hợp đã thay đổi",
                    "Provider readiness changed", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return new ProviderConnectionStatusDto(_paymentProvider.ProviderName, _paymentProvider.IsSimulated, paymentReady,
            _shippingProvider.ProviderName, _shippingProvider.IsSimulated, shippingReady, _email.IsSimulated, _aiProvider.ProviderName, _aiProvider.IsSimulated,
            settings is not null && (_email.IsSimulated ? settings.EmailProviderMode == "LocalSimulation" : settings.EmailProviderMode == "Smtp" && _configuration.GetValue<bool>("LiveProviders:SmtpIntegrationVerified")),
            settings is not null && (_aiProvider.IsSimulated ? settings.AiProviderMode == "LocalSimulation" : _aiProvider.ProviderName == CloudflareWorkersAiFreeAdapter.Mode && settings.AiProviderMode == CloudflareWorkersAiFreeAdapter.Mode && _configuration.GetValue<bool>("CloudflareAi:LiveSmokeVerified")));
    }

    // --- 4. Seller Full Catalog, Category, Occasion & PackingProfile CRUD ---
    public async Task<ProductDetailDto> UpdateProductAsync(Guid productId, string sellerId, UpdateProductRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var prod = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Occasion)
            .Include(p => p.Variants)
            .Include(p => p.Images)
            .Include(p => p.ProductOccasions).ThenInclude(po => po.Occasion)
            .Include(p => p.ProductRecipients).ThenInclude(pr => pr.RecipientGroup)
            .FirstOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw new KeyNotFoundException("Product not found.");
        if (prod.IsDiscontinued && req.IsPublished)
        {
            throw new DomainException("PRODUCT_DISCONTINUED", "Discontinued products cannot be republished.");
        }

        if (req.IsPublished && !prod.IsPublished)
            await EnsurePublicationPrerequisitesAsync(prod.Variants.Any(v => v.IsActive && v.PriceVnd > 0), ct);
        if (!await _db.Categories.AnyAsync(c => c.Id == req.CategoryId, ct))
        {
            throw new DomainException("INVALID_CATEGORY", "Specified category does not exist.", StatusCodes.Status400BadRequest);
        }

        // Validate & reconcile optional occasion(s) coherently across both legacy OccasionId and M:N ProductOccasions
        var resolvedOccIds = new List<Guid>();
        if (req.OccasionId.HasValue)
        {
            if (req.OccasionId.Value == Guid.Empty)
                throw new DomainException("INVALID_OCCASION", "OccasionId cannot be an empty GUID.", StatusCodes.Status400BadRequest);
            resolvedOccIds.Add(req.OccasionId.Value);
        }
        if (req.OccasionIds is not null)
        {
            foreach (var oid in req.OccasionIds)
            {
                if (oid == Guid.Empty)
                    throw new DomainException("INVALID_OCCASION", "OccasionIds cannot contain an empty GUID.", StatusCodes.Status400BadRequest);
                if (!resolvedOccIds.Contains(oid))
                    resolvedOccIds.Add(oid);
            }
        }
        if (resolvedOccIds.Count > 0)
        {
            var existingCount = await _db.Occasions.CountAsync(o => resolvedOccIds.Contains(o.Id), ct);
            if (existingCount != resolvedOccIds.Count)
                throw new DomainException("INVALID_OCCASION", "One or more specified occasion IDs do not exist.", StatusCodes.Status400BadRequest);
        }

        prod.NameVi = req.NameVi.Trim();
        prod.NameEn = req.NameEn.Trim();
        prod.DescriptionVi = req.DescriptionVi.Trim();
        prod.DescriptionEn = req.DescriptionEn.Trim();
        prod.NormalizedSearchText = TextNormalizer.NormalizeSearch($"{prod.NameVi} {prod.NameEn} {prod.Slug}");
        prod.CategoryId = req.CategoryId;
        prod.IsPublished = req.IsPublished;
        prod.PrimaryImageUrl = req.PrimaryImageUrl?.Trim();

        // Keep legacy nullable OccasionId and M:N ProductOccasions strictly coherent
        if (req.OccasionIds is not null)
        {
            _db.ProductOccasions.RemoveRange(prod.ProductOccasions);
            foreach (var oid in resolvedOccIds)
            {
                _db.ProductOccasions.Add(new ProductOccasion { ProductId = prod.Id, OccasionId = oid });
            }
            prod.OccasionId = resolvedOccIds.Count > 0 ? resolvedOccIds[0] : null;
        }
        else if (req.OccasionId.HasValue)
        {
            prod.OccasionId = req.OccasionId.Value;
            if (!prod.ProductOccasions.Any(po => po.OccasionId == req.OccasionId.Value))
            {
                _db.ProductOccasions.Add(new ProductOccasion { ProductId = prod.Id, OccasionId = req.OccasionId.Value });
            }
        }
        else
        {
            // Explicitly cleared legacy OccasionId (null) without OccasionIds -> clear both legacy pointer and M:N associations
            prod.OccasionId = null;
            if (prod.ProductOccasions.Count > 0)
            {
                _db.ProductOccasions.RemoveRange(prod.ProductOccasions);
            }
        }


        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var reloaded = await _db.Products
            .Include(p => p.Category)
            .Include(p => p.Occasion)
            .Include(p => p.Variants)
            .Include(p => p.Images)
            .Include(p => p.ProductOccasions).ThenInclude(po => po.Occasion)
            .Include(p => p.ProductRecipients).ThenInclude(pr => pr.RecipientGroup)
            .FirstAsync(p => p.Id == prod.Id, ct);

        return new ProductDetailDto(reloaded.Id, reloaded.Slug, reloaded.NameVi, reloaded.NameEn, reloaded.DescriptionVi, reloaded.DescriptionEn,
            new CategoryDto(reloaded.Category.Id, reloaded.Category.Slug, reloaded.Category.NameVi, reloaded.Category.NameEn),
            reloaded.Occasion is null ? null : new OccasionDto(reloaded.Occasion.Id, reloaded.Occasion.Slug, reloaded.Occasion.NameVi, reloaded.Occasion.NameEn, reloaded.Occasion.DisplayOrder),
            reloaded.Kind, reloaded.IsPublished, reloaded.PrimaryImageUrl,
            reloaded.Variants.Where(v => v.IsActive).OrderBy(v => v.PriceVnd).Select(v => new ProductVariantDto(v.Id, v.Sku, v.NameVi, v.NameEn, v.PriceVnd,
                v.AvailableQty, v.AllowBackorder, Math.Max(0, v.BackorderCapacityLimit - v.BackorderUsedQty),
                v.EstimatedLeadTimeDays, v.ComputeAvailability(),
                v.ColorCode, v.ColorNameVi, v.ColorNameEn, v.SizeCode, v.SizeNameVi, v.SizeNameEn,
                v.DepositModeOverride, v.DepositPercentOverride, v.DepositFixedVndOverride)).ToList(),
            reloaded.Images.OrderBy(i => i.DisplayOrder).Select(i => new ProductImageDto(i.Id, i.MediaId, i.ImageUrl, i.AltTextVi, i.AltTextEn, i.DisplayOrder, i.IsCover)).ToList(),
            reloaded.ProductOccasions.Select(po => new OccasionDto(po.Occasion.Id, po.Occasion.Slug, po.Occasion.NameVi, po.Occasion.NameEn, po.Occasion.DisplayOrder)).ToList(),
            reloaded.ProductRecipients.Select(pr => new RecipientGroupDto(pr.RecipientGroup.Id, pr.RecipientGroup.Slug, pr.RecipientGroup.NameVi, pr.RecipientGroup.NameEn, pr.RecipientGroup.DisplayOrder)).ToList());
    }

    public async Task<ProductVariantDto> AddVariantAsync(Guid productId, CreateProductVariantRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);",ct);
        var prod = await _db.Products.FirstOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw new KeyNotFoundException("Product not found.");
        if (prod.IsDiscontinued) throw new DomainException("PRODUCT_DISCONTINUED","Discontinued product cannot receive new variants.");
        CatalogAndCustomService.ValidateDepositOverride(req.DepositModeOverride,req.DepositPercentOverride,req.DepositFixedVndOverride,req.PriceVnd);
        if (req.PackingProfileId.HasValue && !await _db.PackingProfiles.AnyAsync(p=>p.Id==req.PackingProfileId.Value, ct))
            throw new DomainException("INVALID_PACKING_PROFILE","Selected packing profile not found.");
        var sku = req.Sku.Trim().ToUpperInvariant();
        if (await _db.ProductVariants.AnyAsync(v => v.Sku == sku, ct))
            throw new DomainException("DUPLICATE_SKU", $"SKU '{sku}' already exists.", StatusCodes.Status409Conflict);

        var v = new ProductVariant
        {
            ProductId = prod.Id,
            Sku = sku,
            NameVi = req.NameVi.Trim(),
            NameEn = req.NameEn.Trim(),
            ColorCode = req.ColorCode?.Trim().ToLowerInvariant(),
            ColorNameVi = req.ColorNameVi?.Trim(),
            ColorNameEn = req.ColorNameEn?.Trim(),
            SizeCode = req.SizeCode?.Trim().ToUpperInvariant(),
            SizeNameVi = req.SizeNameVi?.Trim(),
            SizeNameEn = req.SizeNameEn?.Trim(),
            PriceVnd = req.PriceVnd,
            OnHandQty = req.OnHandQty,
            AllowBackorder = req.AllowBackorder,
            BackorderCapacityLimit = req.BackorderCapacityLimit,
            EstimatedLeadTimeDays = req.EstimatedLeadTimeDays,
            DepositModeOverride = req.DepositModeOverride,
            DepositPercentOverride = req.DepositPercentOverride,
            DepositFixedVndOverride = req.DepositFixedVndOverride,
            PackingProfileId = req.PackingProfileId
        };
        _db.ProductVariants.Add(v);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        v.Product = prod;
        return new ProductVariantDto(v.Id, v.Sku, v.NameVi, v.NameEn, v.PriceVnd, v.OnHandQty,
            v.AllowBackorder, v.BackorderCapacityLimit, v.EstimatedLeadTimeDays, v.ComputeAvailability());
    }

    public async Task<CategoryDto> UpsertCategoryAsync(Guid? id, UpsertCategoryRequest req, CancellationToken ct)
    {
        var cat = id.HasValue ? await _db.Categories.FindAsync(new object[] { id.Value }, ct) : null;
        if (cat is null)
        {
            cat = new Category { Slug = req.Slug.Trim().ToLowerInvariant() };
            _db.Categories.Add(cat);
        }
        cat.NameVi = req.NameVi.Trim();
        cat.NameEn = req.NameEn.Trim();
        cat.IsActive = req.IsActive;
        await _db.SaveChangesAsync(ct);
        return new CategoryDto(cat.Id, cat.Slug, cat.NameVi, cat.NameEn);
    }

    public async Task<OccasionDto> UpsertOccasionAsync(Guid? id, UpsertOccasionRequest req, CancellationToken ct)
    {
        var occ = id.HasValue ? await _db.Occasions.FindAsync(new object[] { id.Value }, ct) : null;
        if (occ is null)
        {
            occ = new Occasion { Slug = req.Slug.Trim().ToLowerInvariant() };
            _db.Occasions.Add(occ);
        }
        occ.NameVi = req.NameVi.Trim();
        occ.NameEn = req.NameEn.Trim();
        occ.DisplayOrder = req.DisplayOrder;
        occ.IsActive = req.IsActive;
        await _db.SaveChangesAsync(ct);
        return new OccasionDto(occ.Id, occ.Slug, occ.NameVi, occ.NameEn, occ.DisplayOrder);
    }

    public async Task<IReadOnlyList<PackingProfileDto>> ListPackingProfilesAsync(CancellationToken ct) =>
        await _db.PackingProfiles.OrderBy(p => p.WeightGrams)
            .Select(p => new PackingProfileDto(p.Id, p.Name, p.WeightGrams, p.LengthCm, p.WidthCm, p.HeightCm, p.CanShareParcel))
            .ToListAsync(ct);

    public async Task<PackingProfileDto> UpsertPackingProfileAsync(Guid? id, UpsertPackingProfileRequest req, CancellationToken ct)
    {
        var p = id.HasValue ? await _db.PackingProfiles.FindAsync(new object[] { id.Value }, ct) : null;
        if (p is null)
        {
            p = new PackingProfile();
            _db.PackingProfiles.Add(p);
        }
        p.Name = req.Name.Trim();
        p.WeightGrams = req.WeightGrams;
        p.LengthCm = req.LengthCm;
        p.WidthCm = req.WidthCm;
        p.HeightCm = req.HeightCm;
        p.CanShareParcel = req.CanShareParcel;
        await _db.SaveChangesAsync(ct);
        return new PackingProfileDto(p.Id, p.Name, p.WeightGrams, p.LengthCm, p.WidthCm, p.HeightCm, p.CanShareParcel);
    }

    // --- 5. Commercialization Consent -> Draft Catalog Product (B06 / FR-11) & Custom Cancel / Q10 Reminder ---
    public async Task<ProductDetailDto> DraftProductFromCustomRequestAsync(Guid customRequestId, Guid categoryId, string sellerId, CancellationToken ct)
    {
        var customReq = await _db.CustomDesignRequests.Include(r => r.CommercializationConsent).Include(r => r.Quotes)
            .FirstOrDefaultAsync(r => r.Id == customRequestId, ct)
            ?? throw new KeyNotFoundException("Custom design request not found.");

        if (customReq.CommercializationConsent?.CustomerGranted != true)
        {
            throw new UnauthorizedAccessException("Customer has not granted commercialization consent for this custom design (B06).");
        }

        var cat = await _db.Categories.FindAsync(new object[] { categoryId }, ct) ?? throw new KeyNotFoundException("Category not found.");
        var basePrice = customReq.Quotes.OrderByDescending(q => q.VersionNumber).FirstOrDefault()?.ItemPriceVnd ?? 500_000;
        var slug = $"custom-edition-{customReq.Id.ToString("N")[..8]}";
        if (await _db.Products.AnyAsync(p => p.Slug == slug, ct))
        {
            throw new DomainException("DUPLICATE_DRAFT_PRODUCT", "A draft product has already been created from this custom design.", StatusCodes.Status409Conflict);
        }

        var prod = new Product
        {
            Slug = slug,
            NameVi = customReq.Title,
            NameEn = customReq.Title,
            DescriptionVi = customReq.BriefDescription,
            DescriptionEn = customReq.BriefDescription,
            CategoryId = cat.Id,
            Kind = ProductKind.Backorderable,
            IsPublished = false // Draft only until Seller reviews & publishes
        };
        _db.Products.Add(prod);
        var variant = new ProductVariant
        {
            ProductId = prod.Id,
            Sku = $"CED-{customReq.Id.ToString("N")[..6].ToUpperInvariant()}",
            NameVi = "Phiên bản tiêu chuẩn",
            NameEn = "Standard Edition",
            PriceVnd = basePrice,
            OnHandQty = 0,
            AllowBackorder = true,
            BackorderCapacityLimit = 5,
            EstimatedLeadTimeDays = 7
        };
        _db.ProductVariants.Add(variant);
        await _db.SaveChangesAsync(ct);

        variant.Product = prod;
        return new ProductDetailDto(prod.Id, prod.Slug, prod.NameVi, prod.NameEn, prod.DescriptionVi, prod.DescriptionEn,
            new CategoryDto(cat.Id, cat.Slug, cat.NameVi, cat.NameEn), null, prod.Kind, prod.IsPublished, prod.PrimaryImageUrl,
            new[] { new ProductVariantDto(variant.Id, variant.Sku, variant.NameVi, variant.NameEn, variant.PriceVnd, 0, true, 5, 7, variant.ComputeAvailability()) });
    }

    public async Task CancelCustomRequestAsync(Guid requestId, string userId, string role, CancellationToken ct)
    {
        if (role != AppRoles.Seller && role != AppRoles.Customer)
            throw new UnauthorizedAccessException("Only Seller or owning Customer may cancel custom design requests.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        // Serialize against accepted-quote conversion, revisions, and order creation.
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var entity = await _db.CustomDesignRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new KeyNotFoundException("Custom design request not found.");
        if (role == AppRoles.Customer && entity.CustomerId != userId)
            throw new UnauthorizedAccessException("Cannot cancel another customer's request.");
        if (entity.ConvertedOrderId.HasValue)
            throw new DomainException("ALREADY_CONVERTED", "Custom request already converted to an order; use After-Sales cancellation.");

        entity.Status = CustomRequestStatus.Cancelled;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<int> SendCustomReminderAsync(Guid requestId, string sellerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042010);", ct);
        var entity = await _db.CustomDesignRequests.FirstOrDefaultAsync(r => r.Id == requestId, ct)
            ?? throw new KeyNotFoundException("Custom design request not found.");
        if (entity.Status is CustomRequestStatus.Cancelled or CustomRequestStatus.ProofApproved || entity.ReminderCount >= 3 ||
            entity.LastReminderSentAtUtc > DateTimeOffset.UtcNow.AddHours(-24))
            throw new DomainException("REMINDER_NOT_DUE", "A reminder is not due or the reminder limit is reached.", StatusCodes.Status409Conflict);
        entity.ReminderCount += 1;
        entity.LastReminderSentAtUtc = DateTimeOffset.UtcNow;
        await EmitNotificationAsync(entity.CustomerId, "CustomDesign",
            $"Nhắc duyệt yêu cầu thiết kế: {entity.Title}",
            $"Reminder for custom design request: {entity.Title}",
            "Shop đang chờ phản hồi/duyệt mẫu từ bạn để tiếp tục tiến độ.",
            "The Seller is waiting for your approval/reply to proceed.",
            $"/account/custom-requests/{entity.Id}", ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return entity.ReminderCount;
    }

    // --- 6. Cart Quantity Update & Guest Cart Merge (FR-12) ---
    public async Task UpdateCartItemQuantityAsync(string customerId, Guid itemId, int quantity, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var cart = await _db.Carts.Include(c => c.Items).ThenInclude(i => i.Variant).ThenInclude(v => v.Product)
            .FirstOrDefaultAsync(c => c.CustomerId == customerId, ct) ?? throw new KeyNotFoundException("Cart not found.");
        var item = cart.Items.FirstOrDefault(i => i.Id == itemId) ?? throw new KeyNotFoundException("Cart item not found.");
        if (quantity == 0)
            _db.CartItems.Remove(item);
        else
        {
            CartRules.ValidateLineQuantity(quantity);
            // Stale cart lines remain removable/reducible, but cannot be increased when no longer sellable.
            if (quantity > item.Quantity && (!CartRules.IsVisibleCatalogVariant(item.Variant) ||
                    item.Variant.ComputeAvailability() == ProductAvailabilityStatus.Unavailable))
                throw new DomainException("PRODUCT_NOT_AVAILABLE_FOR_SALE", "Unavailable items cannot be increased in the cart.");
            item.Quantity = quantity;
        }
        cart.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task MergeGuestCartAsync(string customerId, MergeCartRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var cart = await _db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);
        if (cart is null)
        {
            cart = new Cart { CustomerId = customerId };
            _db.Carts.Add(cart);
        }

        foreach (var entry in req.Items.GroupBy(x => x.VariantId).Select(g => new { VariantId = g.Key, Quantity = g.Sum(x => (long)x.Quantity) }))
        {
            var variant = await _db.ProductVariants.Include(v => v.Product)
                .FirstOrDefaultAsync(v => v.Id == entry.VariantId && v.IsActive, ct);
            // Preserve guest merge behaviour: skip invalid/unavailable lines, including hidden/draft/discontinued products.
            if (variant is null || !CartRules.IsVisibleCatalogVariant(variant) ||
                variant.ComputeAvailability() == ProductAvailabilityStatus.Unavailable) continue;

            var existing = cart.Items.FirstOrDefault(i => i.VariantId == variant.Id);
            var quantity = CartRules.ValidateLineQuantity((long)(existing?.Quantity ?? 0) + entry.Quantity);
            if (existing is null)
                _db.CartItems.Add(new CartItem { CartId = cart.Id, VariantId = variant.Id, Quantity = quantity });
            else
                existing.Quantity = quantity;
        }
        cart.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // --- 7. Order Item Preparation (B07), Payment History, After-Sales/Refund Lists & Q06 Delay ---
    public async Task UpdateOrderItemPreparationAsync(Guid orderId, Guid itemId, ItemPreparationStatus status, CancellationToken ct)
    {
        var item = await _db.OrderItems.FirstOrDefaultAsync(i => i.OrderId == orderId && i.Id == itemId, ct)
            ?? throw new KeyNotFoundException("Order item not found.");
        item.PreparationStatus = status;
        var order = await _db.Orders.FindAsync(new object[] { orderId }, ct);
        if (order is not null && order.Status == OrderStatus.Confirmed && status == ItemPreparationStatus.InProgress)
        {
            order.Status = OrderStatus.InProgress;
            order.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<PaymentTransactionDto>> ListOrderPaymentsAsync(Guid orderId, string userId, string role, CancellationToken ct)
    {
        if (role != AppRoles.Seller && role != AppRoles.Customer)
            throw new UnauthorizedAccessException("Private order payment history is restricted to Seller or owning Customer (ADR-08).");
        var order = await _db.Orders.FindAsync(new object[] { orderId }, ct) ?? throw new KeyNotFoundException("Order not found.");
        if (role == AppRoles.Customer && order.CustomerId != userId)
            throw new UnauthorizedAccessException("Cannot view another customer's payment history.");

        return await _db.PaymentTransactions
            .Where(t => t.OrderId == orderId)
            .OrderByDescending(t => t.ReceivedAtUtc)
            .Select(t => new PaymentTransactionDto(t.Id, t.OrderId, t.ProviderName, t.ProviderTransactionId, t.PaymentReference, t.AmountVnd, t.Status, t.IsSimulated, t.ReceivedAtUtc, t.ParentPaymentTransactionId))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AfterSalesCaseDto>> ListAfterSalesCasesAsync(string userId, string role, CancellationToken ct)
    {
        if (role != AppRoles.Seller && role != AppRoles.Customer)
            throw new UnauthorizedAccessException("Private after-sales cases are restricted to Seller or owning Customer (ADR-08).");
        var q = _db.AfterSalesCases.AsQueryable();
        if (role == AppRoles.Customer)
        {
            var myOrderIds = await _db.Orders.Where(o => o.CustomerId == userId).Select(o => o.Id).ToListAsync(ct);
            q = q.Where(c => myOrderIds.Contains(c.OrderId));
        }

        return await q.OrderByDescending(c => c.CreatedAtUtc)
            .Select(c => new AfterSalesCaseDto(c.Id, c.OrderId, c.OpenedByUserId, c.Type, c.Status, c.Reason, c.InspectionPassed, c.StockRestored, c.ResolutionNotes, c.CreatedAtUtc, c.OrderItemId, c.AffectedQty, c.ProposedNewDeadline, c.CustomerAcceptedDelay))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<RefundRecordDto>> ListRefundsAsync(string userId, string role, CancellationToken ct)
    {
        if (role != AppRoles.Seller && role != AppRoles.Customer)
            throw new UnauthorizedAccessException("Private refund records are restricted to Seller or owning Customer (ADR-08).");
        var q = _db.RefundRecords.AsQueryable();
        if (role == AppRoles.Customer)
        {
            var myOrderIds = await _db.Orders.Where(o => o.CustomerId == userId).Select(o => o.Id).ToListAsync(ct);
            q = q.Where(r => myOrderIds.Contains(r.OrderId));
        }

        return await q.OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => new RefundRecordDto(r.Id, r.OrderId, r.AfterSalesCaseId, r.IdempotencyKey, r.AmountVnd, r.Status, r.ExecutionMode, r.ExternalReference, r.CreatedAtUtc, r.ExecutedAtUtc, r.ExecutionAttempt, r.LastFailureReason))
            .ToListAsync(ct);
    }

    public async Task<AfterSalesCaseDto> ProposeDeadlineDelayAsync(Guid orderId, string sellerId, ProposeDeadlineDelayRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await _checkout.AcquireOrderLockAsync(orderId, ct);
        var order = await _checkout.LoadOrderFullAsync(orderId, ct);
        var proposed = CustomCommitmentDeadline.EndOfVietnamDayUtc(req.ProposedNewDeadline);
        if (proposed <= DateTimeOffset.UtcNow || order.Status is OrderStatus.PartiallyShipped or OrderStatus.Shipped or OrderStatus.Delivered or OrderStatus.Completed or OrderStatus.Cancelled ||
            order.Shipments.Any(s => s.Status != ShipmentStatus.PendingDispatch || s.DispatchIntentState is DispatchIntentState.PendingExternal or DispatchIntentState.UnknownExternal))
            throw new DomainException("INVALID_DELAY_PROPOSAL", "A future deadline can be proposed only before shipment or cancellation.", StatusCodes.Status409Conflict);
        var existing = await _db.AfterSalesCases.Where(c => c.OrderId == order.Id && c.Type == AfterSalesType.DeadlineDelay &&
            (c.Status == AfterSalesStatus.Open || c.Status == AfterSalesStatus.UnderReview) && !c.CustomerAcceptedDelay.HasValue).ToListAsync(ct);
        if (existing.Count > 1 || existing.Any(c => c.ProposedNewDeadline.HasValue))
            throw new DomainException("DELAY_ALREADY_PENDING", "A deadline proposal is already awaiting customer decision.", StatusCodes.Status409Conflict);
        var delayCase = existing.SingleOrDefault();
        if (delayCase is null)
        {
            delayCase = new AfterSalesCase { OrderId = order.Id, OpenedByUserId = sellerId, Type = AfterSalesType.DeadlineDelay, Status = AfterSalesStatus.Open };
            _db.AfterSalesCases.Add(delayCase);
        }
        delayCase.Reason = req.Reason.Trim();
        delayCase.ProposedNewDeadline = req.ProposedNewDeadline;
        delayCase.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToAccountAsync(_db, order.CustomerId, AppRoles.Customer, "N18", $"{delayCase.Id}:proposal",
            "AfterSalesCase", delayCase.Id.ToString(), $"/account/orders/{order.Id}", "Đề xuất thay đổi thời hạn giao hàng",
            "Delivery deadline adjustment proposed", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new AfterSalesCaseDto(delayCase.Id, delayCase.OrderId, delayCase.OpenedByUserId, delayCase.Type,
            delayCase.Status, delayCase.Reason, delayCase.InspectionPassed, delayCase.StockRestored, delayCase.ResolutionNotes, delayCase.CreatedAtUtc, delayCase.OrderItemId, delayCase.AffectedQty, delayCase.ProposedNewDeadline, delayCase.CustomerAcceptedDelay);
    }

    public async Task<AfterSalesCaseDto> RespondDeadlineDelayAsync(Guid caseId, string customerId, RespondDeadlineDelayRequest req, CancellationToken ct)
    {
        var caseRef = await _db.AfterSalesCases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == caseId && x.Type == AfterSalesType.DeadlineDelay, ct)
            ?? throw new KeyNotFoundException("Deadline delay case not found.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        await _checkout.AcquireOrderLockAsync(caseRef.OrderId, ct);
        var c = await _db.AfterSalesCases.SingleAsync(x => x.Id == caseId, ct);
        var order = await _checkout.LoadOrderFullAsync(c.OrderId, ct);
        if (order.CustomerId != customerId)
            throw new UnauthorizedAccessException("Cannot respond to another customer's delay proposal.");
        if (c.CustomerAcceptedDelay.HasValue || c.Status is not (AfterSalesStatus.Open or AfterSalesStatus.UnderReview) || !c.ProposedNewDeadline.HasValue)
            throw new DomainException("DELAY_NOT_PENDING", "A valid pending deadline proposal is required.", StatusCodes.Status409Conflict);
        if (req.AcceptDelay && CustomCommitmentDeadline.EndOfVietnamDayUtc(c.ProposedNewDeadline.Value) <= DateTimeOffset.UtcNow)
            throw new DomainException("DELAY_PROPOSAL_EXPIRED", "The proposed deadline has elapsed; request a new agreement.", StatusCodes.Status409Conflict);
        if (order.Status is OrderStatus.PartiallyShipped or OrderStatus.Shipped or OrderStatus.Delivered or OrderStatus.Completed or OrderStatus.Cancelled)
            throw new DomainException("INVALID_ORDER_STATE", $"Cannot respond to delay proposal when order status is {order.Status}.");

        c.CustomerAcceptedDelay = req.AcceptDelay;
        c.ResolutionNotes = req.CustomerNotes?.Trim();
        c.Status = req.AcceptDelay ? AfterSalesStatus.Resolved : AfterSalesStatus.Approved;
        if (!req.AcceptDelay)
        {
            await _checkout.StagePreDispatchCancellationAsync(order, customerId, DateTimeOffset.UtcNow, ct);
            foreach (var request in await _db.CustomDesignRequests.Where(r => r.ConvertedOrderId == order.Id).ToListAsync(ct))
            {
                request.Status = CustomRequestStatus.Cancelled;
                request.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
            // Seller-caused delay: reserve the remaining received funds for review; never invent a bank payout.
            var alreadyReserved = await _db.RefundRecords.Where(r => r.OrderId == order.Id && r.Status != RefundStatus.Rejected)
                .SumAsync(r => (long?)r.AmountVnd, ct) ?? 0;
            var refundable = Math.Max(0, order.PaidAmountVnd - alreadyReserved);
            if (refundable > 0)
                _db.RefundRecords.Add(new RefundRecord { OrderId = order.Id, AfterSalesCaseId = c.Id,
                    IdempotencyKey = $"deadline-rejection:{c.Id:N}", AmountVnd = refundable,
                    Status = RefundStatus.PendingApproval, ExecutionMode = "Manual" });
        }
        else if (c.ProposedNewDeadline.HasValue)
        {
            var custom = await _db.CustomDesignRequests.Where(r => r.ConvertedOrderId == order.Id).ToListAsync(ct);
            if (custom.Any(r => !r.CommitmentSatisfiedAtUtc.HasValue))
                throw new DomainException("COMMITMENT_CLOCK_UNKNOWN", "A confirmed custom agreement is required to change its commitment deadline.", StatusCodes.Status409Conflict);
            foreach (var request in custom)
                request.CommittedDeadlineUtc = CustomCommitmentDeadline.EndOfVietnamDayUtc(c.ProposedNewDeadline.Value);

        }
        c.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N18", $"{c.Id}:decision",
            "AfterSalesCase", c.Id.ToString(), $"/seller/orders/{order.Id}", "Khách hàng phản hồi đề xuất thời hạn",
            "Customer responded to revised delivery deadline", CommerceNotifications.EmailMode.Optional, ct);
        await InventoryNotificationProjection.StageChangedVariantsAsync(_db, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new AfterSalesCaseDto(c.Id, c.OrderId, c.OpenedByUserId, c.Type, c.Status, c.Reason, c.InspectionPassed, c.StockRestored, c.ResolutionNotes, c.CreatedAtUtc, c.OrderItemId, c.AffectedQty, c.ProposedNewDeadline, c.CustomerAcceptedDelay);
    }

    // --- 8. Review Summary & Moderation + Voucher Edit + Weekly/Monthly Leaderboard ---
    public async Task<ProductReviewSummaryDto> GetProductReviewSummaryAsync(Guid productId, CancellationToken ct)
    {
        var ratings = await _db.ProductReviews
            .Where(r => r.ProductId == productId && !r.IsHidden)
            .Select(r => r.Rating)
            .ToListAsync(ct);

        var dist = Enumerable.Range(1, 5).ToDictionary(star => star, star => ratings.Count(r => r == star));
        var avg = ratings.Count == 0 ? 0.0 : Math.Round(ratings.Average(), 2);
        return new ProductReviewSummaryDto(productId, avg, ratings.Count, dist);
    }

    public async Task SetReviewVisibilityAsync(Guid reviewId, bool isHidden, CancellationToken ct)
    {
        var r = await _db.ProductReviews.FindAsync(new object[] { reviewId }, ct) ?? throw new KeyNotFoundException("Review not found.");
        if (isHidden) throw new DomainException("REVIEW_MODERATION_REASON_REQUIRED", "Use moderation with a documented policy violation.", StatusCodes.Status409Conflict);
        r.IsHidden = false;
        var reports = await _db.ReviewReports.Where(rep => rep.ReviewId == reviewId && !rep.Resolved).ToListAsync(ct);
        foreach (var rep in reports) rep.Resolved = true;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<ReviewReportDto>> ListReviewReportsAsync(CancellationToken ct) =>
        await _db.ReviewReports.OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => new ReviewReportDto(r.Id, r.ReviewId, r.ReportedByUserId, r.Reason, r.Resolved, r.CreatedAtUtc))
            .ToListAsync(ct);

    public async Task<VoucherDto> UpdateVoucherAsync(Guid voucherId, UpdateVoucherRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var v = await _db.Vouchers.FindAsync(new object[] { voucherId }, ct) ?? throw new KeyNotFoundException("Voucher not found.");
        if (req.UsageLimit < v.UsedCount) throw new DomainException("VOUCHER_USAGE_IN_USE","Usage limit cannot be below redeemed vouchers.",StatusCodes.Status409Conflict);
        if (req.IsActive && (req.ExpiresAtUtc <= v.StartsAtUtc || req.ExpiresAtUtc <= DateTimeOffset.UtcNow))
            throw new DomainException("INVALID_VOUCHER_TIME","Active voucher expiration must be after its start and in the future.");
        if (!string.IsNullOrWhiteSpace(req.RequiredTierCode) && !await _db.MembershipTierRules.AnyAsync(t=>t.Code==req.RequiredTierCode,ct))
            throw new DomainException("INVALID_VOUCHER_TIER","Required membership tier is not configured.");
        v.TitleVi = req.TitleVi.Trim();
        v.TitleEn = req.TitleEn.Trim();
        v.MinOrderSubtotalVnd = req.MinOrderSubtotalVnd;
        v.UsageLimit = req.UsageLimit;
        v.RequiredTierCode = req.RequiredTierCode;
        v.IsActive = req.IsActive;
        v.ExpiresAtUtc = req.ExpiresAtUtc;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new VoucherDto(v.Id, v.Code, v.TitleVi, v.TitleEn, v.DiscountType, v.DiscountValue, v.MaxDiscountVnd,
            v.MinOrderSubtotalVnd, v.UsageLimit, v.UsedCount, v.RequiredTierCode, v.IsActive, v.ExpiresAtUtc,v.Group,v.AllowCustomItems,v.PerCustomerLimit,v.IsPrivate,v.IncompatibleWithGroupsCsv,v.StartsAtUtc,v.AssignedCustomerId);
    }

    public async Task<IReadOnlyList<LeaderboardEntryDto>> GetLeaderboardByPeriodAsync(string period, CancellationToken ct)
    {
        // A-P0-8: Strictly unified with canonical LoyaltyLeaderboardService (VN SpendLedger + tie-break + consent)
        var periodType = string.Equals(period, "weekly", StringComparison.OrdinalIgnoreCase)
            ? LeaderboardPeriodType.Weekly
            : LeaderboardPeriodType.Monthly;
        var canonical = await _loyalty.GetPublicLeaderboardAsync(periodType, periodKey: null, topN: 10, ct);
        return canonical
            .Select(e => new LeaderboardEntryDto(
                e.RankPosition,
                e.IsOptedOut ? "Hidden (Opted Out)" : (e.DisplayName ?? string.Empty),
                e.ClampedSpendVnd ?? 0,
                e.TierCode ?? string.Empty))
            .ToList();
    }

    public async Task<ProductDetailDto> PublishProductAsync(Guid productId, string sellerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var prod = await _db.Products.Include(p => p.Category).Include(p => p.Occasion).Include(p => p.Variants).Include(p => p.Images)
            .Include(p => p.ProductOccasions).ThenInclude(po => po.Occasion)
            .Include(p => p.ProductRecipients).ThenInclude(pr => pr.RecipientGroup)
            .FirstOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw new KeyNotFoundException("Product not found.");
        if (prod.IsDiscontinued)
            throw new DomainException("PRODUCT_DISCONTINUED", "Discontinued products cannot be published.");

        await EnsurePublicationPrerequisitesAsync(prod.Variants.Any(v => v.IsActive && v.PriceVnd > 0), ct);

        prod.IsPublished = true;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToProductDetailDto(prod);
    }

    public async Task<ProductDetailDto> HideProductAsync(Guid productId, string sellerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var prod = await _db.Products.Include(p => p.Category).Include(p => p.Occasion).Include(p => p.Variants).Include(p => p.Images)
            .Include(p => p.ProductOccasions).ThenInclude(po => po.Occasion)
            .Include(p => p.ProductRecipients).ThenInclude(pr => pr.RecipientGroup)
            .FirstOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw new KeyNotFoundException("Product not found.");
        prod.IsPublished = false;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToProductDetailDto(prod);
    }

    public async Task<ProductDetailDto> DiscontinueProductAsync(Guid productId, string sellerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var prod = await _db.Products.Include(p => p.Category).Include(p => p.Occasion).Include(p => p.Variants).Include(p => p.Images)
            .Include(p => p.ProductOccasions).ThenInclude(po => po.Occasion)
            .Include(p => p.ProductRecipients).ThenInclude(pr => pr.RecipientGroup)
            .FirstOrDefaultAsync(p => p.Id == productId, ct)
            ?? throw new KeyNotFoundException("Product not found.");
        prod.IsDiscontinued = true;
        prod.IsPublished = false;
        foreach (var v in prod.Variants) v.IsActive = false;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToProductDetailDto(prod);
    }

    private async Task EnsurePublicationPrerequisitesAsync(bool hasActivePricedVariant, CancellationToken ct)
    {
        var settings = await _db.StoreSettings.FirstOrDefaultAsync(ct);
        var missing = new List<string>();
        if (settings is null || string.IsNullOrWhiteSpace(settings.StoreNameVi)) missing.Add("StoreProfile");
        if (settings is null || string.IsNullOrWhiteSpace(settings.PickupAddressLine) || string.IsNullOrWhiteSpace(settings.PickupProvinceCode) || string.IsNullOrWhiteSpace(settings.PickupWardCode)) missing.Add("StorePickupLocality");
        if (!hasActivePricedVariant) missing.Add("ActivePricedVariant");
        if (missing.Count > 0) throw new PrerequisiteMissingException("Complete store profile, pickup and active priced variant before publication.", missing, "/seller/settings");
    }

    private static ProductDetailDto ToProductDetailDto(Product prod) =>
        new(prod.Id, prod.Slug, prod.NameVi, prod.NameEn, prod.DescriptionVi, prod.DescriptionEn,
            new CategoryDto(prod.Category.Id, prod.Category.Slug, prod.Category.NameVi, prod.Category.NameEn),
            prod.Occasion is null ? null : new OccasionDto(prod.Occasion.Id, prod.Occasion.Slug, prod.Occasion.NameVi, prod.Occasion.NameEn, prod.Occasion.DisplayOrder),
            prod.Kind, prod.IsPublished, prod.PrimaryImageUrl,
            prod.Variants.Where(v => v.IsActive).Select(v => new ProductVariantDto(v.Id, v.Sku, v.NameVi, v.NameEn, v.PriceVnd,
                v.AvailableQty, v.AllowBackorder, Math.Max(0, v.BackorderCapacityLimit - v.BackorderUsedQty), v.EstimatedLeadTimeDays, v.ComputeAvailability(),
                v.ColorCode, v.ColorNameVi, v.ColorNameEn, v.SizeCode, v.SizeNameVi,v.SizeNameEn,
                v.DepositModeOverride,v.DepositPercentOverride,v.DepositFixedVndOverride)).ToList(),
            prod.Images.OrderBy(i=>i.DisplayOrder).Select(i=>new ProductImageDto(i.Id,i.MediaId,i.ImageUrl,i.AltTextVi,i.AltTextEn,i.DisplayOrder,i.IsCover)).ToList(),
            prod.ProductOccasions.Select(po=>new OccasionDto(po.Occasion.Id,po.Occasion.Slug,po.Occasion.NameVi,po.Occasion.NameEn,po.Occasion.DisplayOrder)).ToList(),
            prod.ProductRecipients.Select(pr=>new RecipientGroupDto(pr.RecipientGroup.Id,pr.RecipientGroup.Slug,pr.RecipientGroup.NameVi,pr.RecipientGroup.NameEn,pr.RecipientGroup.DisplayOrder)).ToList());

    public async Task EmitNotificationAsync(
        string recipientUserId, string category, string titleVi, string titleEn, string bodyVi, string bodyEn, string? actionUrl, CancellationToken ct)
    {
        var n = new Notification
        {
            RecipientUserId = recipientUserId,
            Category = category,
            TitleVi = titleVi,
            TitleEn = titleEn,
            BodyVi = bodyVi,
            BodyEn = bodyEn,
            ActionUrl = actionUrl
        };
        _db.Notifications.Add(n);
        // Stage only; the notification is visible after the caller commits. Never broadcast uncommitted state.
        await Task.CompletedTask;
    }
}
