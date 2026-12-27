using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed class IdentityAndStoreService
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly JwtTokenService _jwt;
    private readonly IEmailSender _email;

    public IdentityAndStoreService(
        AppDbContext db,
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        JwtTokenService jwt,
        IEmailSender email)
    {
        _db = db;
        _userManager = userManager;
        _signInManager = signInManager;
        _jwt = jwt;
        _email = email;
    }

    public async Task<AuthResponse> RegisterCustomerAsync(RegisterCustomerRequest req, CancellationToken ct)
    {
        var existing = await _userManager.FindByEmailAsync(req.Email.Trim());
        if (existing is not null)
        {
            throw new DomainException("EMAIL_ALREADY_REGISTERED", "An account with this email already exists.", StatusCodes.Status409Conflict);
        }

        var user = new ApplicationUser
        {
            UserName = req.Email.Trim(),
            Email = req.Email.Trim(),
            EmailConfirmed = true,
            FullName = req.FullName.Trim(),
            PreferredLanguage = req.PreferredLanguage == "en" ? "en" : "vi",
            IsActive = true,
            OnboardingCompleted = false
        };

        var result = await _userManager.CreateAsync(user, req.Password);
        if (!result.Succeeded)
        {
            throw new DomainException("REGISTRATION_FAILED", string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        await _userManager.AddToRoleAsync(user, AppRoles.Customer);
        await RecordAuditAsync(user.Id, AppRoles.Customer, "User", user.Id, "RegisterCustomer", new { user.Email }, ct);

        var roles = await _userManager.GetRolesAsync(user);
        var (token, expiresAt) = _jwt.CreateToken(user, roles);
        return new AuthResponse(token, expiresAt, ToProfile(user, roles));
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest req, CancellationToken ct)
    {
        var user = await _userManager.FindByEmailAsync(req.Email.Trim());
        if (user is null || !user.IsActive)
        {
            throw new DomainException("INVALID_CREDENTIALS", "Invalid email or password, or account is locked.", StatusCodes.Status401Unauthorized);
        }

        var check = await _signInManager.CheckPasswordSignInAsync(user, req.Password, lockoutOnFailure: true);
        if (!check.Succeeded)
        {
            throw new DomainException("INVALID_CREDENTIALS", "Invalid email or password.", StatusCodes.Status401Unauthorized);
        }

        if (req.IssueCookie)
        {
            await _signInManager.SignInAsync(user, isPersistent: false);
        }

        var roles = await _userManager.GetRolesAsync(user);
        var (token, expiresAt) = _jwt.CreateToken(user, roles);
        return new AuthResponse(token, expiresAt, ToProfile(user, roles));
    }

    public Task LogoutAsync() => _signInManager.SignOutAsync();

    public async Task<UserProfileDto> GetProfileAsync(string userId)
    {
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        var roles = await _userManager.GetRolesAsync(user);
        return ToProfile(user, roles);
    }

    public async Task<UserProfileDto> UpdateProfileAsync(string userId, UpdateProfileRequest req)
    {
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        user.FullName = req.FullName.Trim();
        user.PreferredLanguage = req.PreferredLanguage;
        await _userManager.UpdateAsync(user);
        var roles = await _userManager.GetRolesAsync(user);
        return ToProfile(user, roles);
    }

    public async Task ChangePasswordAsync(string userId, ChangePasswordRequest req)
    {
        var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
        var res = await _userManager.ChangePasswordAsync(user, req.CurrentPassword, req.NewPassword);
        if (!res.Succeeded)
        {
            throw new DomainException("PASSWORD_CHANGE_FAILED", string.Join("; ", res.Errors.Select(e => e.Description)));
        }
        await _userManager.UpdateSecurityStampAsync(user);
    }

    // --- Owner-only Seller Account Management ---
    public async Task<IReadOnlyList<SellerAccountSummaryDto>> ListSellersAsync(CancellationToken ct)
    {
        var sellers = await _userManager.GetUsersInRoleAsync(AppRoles.Seller);
        return sellers
            .OrderByDescending(s => s.CreatedAtUtc)
            .Select(s => new SellerAccountSummaryDto(s.Id, s.Email ?? "", s.FullName, s.IsActive, s.OnboardingCompleted, s.CreatedAtUtc))
            .ToList();
    }

    public async Task<InviteSellerResponse> InviteSellerAsync(string ownerId, InviteSellerRequest req, CancellationToken ct)
    {
        var email = req.Email.Trim();
        if (await _userManager.FindByEmailAsync(email) is not null)
        {
            throw new DomainException("EMAIL_ALREADY_REGISTERED", "User already exists.", StatusCodes.Status409Conflict);
        }

        var rawToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var invitation = new SellerInvitation
        {
            Email = email,
            FullName = req.FullName.Trim(),
            TokenHash = HashToken(rawToken),
            InvitedByOwnerId = ownerId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddHours(24)
        };
        _db.SellerInvitations.Add(invitation);
        await RecordAuditAsync(ownerId, AppRoles.Owner, "SellerInvitation", invitation.Id.ToString(), "InviteSeller", new { email }, ct);
        await _db.SaveChangesAsync(ct);

        await _email.SendAsync(email, "Seller Invitation - Decorex Handmade Studio", $"Invitation token: {rawToken}", ct);
        return new InviteSellerResponse(invitation.Id, email, rawToken, invitation.ExpiresAtUtc);
    }

    public async Task<AuthResponse> AcceptSellerInvitationAsync(AcceptSellerInvitationRequest req, CancellationToken ct)
    {
        var hash = HashToken(req.Token.Trim());
        var inv = await _db.SellerInvitations
            .Where(i => i.Email == req.Email.Trim() && i.TokenHash == hash && i.AcceptedAtUtc == null)
            .FirstOrDefaultAsync(ct)
            ?? throw new DomainException("INVALID_INVITATION", "Invitation token is invalid or already used.");

        if (inv.ExpiresAtUtc < DateTimeOffset.UtcNow)
        {
            throw new DomainException("INVITATION_EXPIRED", "Invitation token has expired.");
        }

        var seller = new ApplicationUser
        {
            UserName = inv.Email,
            Email = inv.Email,
            EmailConfirmed = true,
            FullName = inv.FullName,
            PreferredLanguage = "vi",
            IsActive = true,
            OnboardingCompleted = false
        };

        var created = await _userManager.CreateAsync(seller, req.Password);
        if (!created.Succeeded)
        {
            throw new DomainException("SELLER_CREATE_FAILED", string.Join("; ", created.Errors.Select(e => e.Description)));
        }

        await _userManager.AddToRoleAsync(seller, AppRoles.Seller);
        inv.AcceptedAtUtc = DateTimeOffset.UtcNow;
        await RecordAuditAsync(seller.Id, AppRoles.Seller, "SellerInvitation", inv.Id.ToString(), "AcceptInvitation", new { inv.Email }, ct);
        await _db.SaveChangesAsync(ct);

        var roles = await _userManager.GetRolesAsync(seller);
        var (token, expiresAt) = _jwt.CreateToken(seller, roles);
        return new AuthResponse(token, expiresAt, ToProfile(seller, roles));
    }

    public async Task SetSellerActiveStatusAsync(string ownerId, string sellerUserId, bool isActive, CancellationToken ct)
    {
        var seller = await _userManager.FindByIdAsync(sellerUserId) ?? throw new KeyNotFoundException("Seller not found.");
        if (!await _userManager.IsInRoleAsync(seller, AppRoles.Seller))
        {
            throw new DomainException("TARGET_NOT_SELLER", "Target account is not a Seller.");
        }

        seller.IsActive = isActive;
        await _userManager.UpdateAsync(seller);
        await _userManager.UpdateSecurityStampAsync(seller);
        await RecordAuditAsync(ownerId, AppRoles.Owner, "User", seller.Id, isActive ? "UnlockSeller" : "LockSeller", new { isActive }, ct);
        await _db.SaveChangesAsync(ct);
    }

    // --- Store Settings & Onboarding ---
    public async Task<StoreSettingsDto> GetStoreSettingsAsync(CancellationToken ct)
    {
        var s = await _db.StoreSettings.FirstOrDefaultAsync(ct) ?? new StoreSettings();
        return ToStoreSettingsDto(s);
    }

    public async Task<StoreSettingsDto> UpdateStoreSettingsAsync(string sellerId, UpdateStoreSettingsRequest req, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(req.PickupProvinceCode) && !string.IsNullOrWhiteSpace(req.PickupWardCode))
        {
            var validWard = await _db.LocalityWards.AnyAsync(w => w.Code == req.PickupWardCode && w.ProvinceCode == req.PickupProvinceCode && w.IsActive, ct);
            if (!validWard)
            {
                throw new DomainException("INVALID_LOCALITY", "Pickup ward does not belong to the selected province.");
            }
        }

        var s = await _db.StoreSettings.FirstOrDefaultAsync(ct);
        if (s is null)
        {
            s = new StoreSettings { Id = 1 };
            _db.StoreSettings.Add(s);
        }

        s.StoreNameVi = req.StoreNameVi.Trim();
        s.StoreNameEn = req.StoreNameEn.Trim();
        s.ContactPhone = req.ContactPhone?.Trim();
        s.ContactEmail = req.ContactEmail?.Trim();
        s.PickupAddressLine = req.PickupAddressLine?.Trim();
        s.PickupProvinceCode = req.PickupProvinceCode?.Trim();
        s.PickupWardCode = req.PickupWardCode?.Trim();
        s.IsStorePaused = req.IsStorePaused;
        s.CodEnabled = req.CodEnabled;
        s.MaxCodAmountVnd = req.MaxCodAmountVnd;
        s.DefaultCatalogDepositPercent = req.DefaultCatalogDepositPercent;
        s.MadeToOrderDepositPercent = req.MadeToOrderDepositPercent;
        s.CustomOrderDepositPercent = req.CustomOrderDepositPercent;
        s.PaymentHoldMinutes = req.PaymentHoldMinutes;
        s.GlobalBackorderCapacityLimit = req.GlobalBackorderCapacityLimit;
        s.ManualAlternateCarrierEnabled = req.ManualAlternateCarrierEnabled;
        s.LoyaltyProgramEnabled = req.LoyaltyProgramEnabled;
        s.FreeAiAssistantEnabled = req.FreeAiAssistantEnabled;
        s.SellerOnboardingCompleted = !string.IsNullOrWhiteSpace(s.StoreNameVi) && !string.IsNullOrWhiteSpace(s.PickupWardCode);
        s.UpdatedAtUtc = DateTimeOffset.UtcNow;
        s.UpdatedByUserId = sellerId;

        await RecordAuditAsync(sellerId, AppRoles.Seller, "StoreSettings", "1", "UpdateStoreSettings", new { s.CodEnabled, s.IsStorePaused }, ct);
        await _db.SaveChangesAsync(ct);
        return ToStoreSettingsDto(s);
    }

    public async Task<OnboardingChecklistDto> GetOnboardingChecklistAsync(string userId, string role, CancellationToken ct)
    {
        if (role == AppRoles.Seller)
        {
            var s = await _db.StoreSettings.FirstOrDefaultAsync(ct) ?? new StoreSettings();
            var hasProducts = await _db.Products.AnyAsync(ct);
            var steps = new List<OnboardingStepDto>
            {
                new("store_profile", "Thiết lập tên tiệm & liên hệ", "Configure store name & contact", !string.IsNullOrWhiteSpace(s.StoreNameVi), "/seller/settings"),
                new("pickup_address", "Cấu hình địa chỉ lấy hàng (Tỉnh/Phường)", "Configure pickup locality (Province/Ward)", !string.IsNullOrWhiteSpace(s.PickupWardCode), "/seller/settings"),
                new("payment_shipping", "Xác nhận kênh thanh toán & vận chuyển", "Verify payment & shipping providers", s.PaymentProviderVerified && s.ShippingProviderVerified, "/seller/settings/integrations"),
                new("first_product", "Đăng sản phẩm đầu tiên", "Publish first product", hasProducts, "/seller/catalog/new")
            };
            return new OnboardingChecklistDto(role, steps.All(x => x.Done), steps);
        }

        if (role == AppRoles.Customer)
        {
            var user = await _userManager.FindByIdAsync(userId) ?? throw new KeyNotFoundException("User not found.");
            var hasAddress = await _db.CustomerAddresses.AnyAsync(a => a.CustomerId == userId, ct);
            var steps = new List<OnboardingStepDto>
            {
                new("profile_name", "Hoàn thiện họ tên & ngôn ngữ", "Complete name & preferred language", !string.IsNullOrWhiteSpace(user.FullName), "/account/profile"),
                new("default_address", "Thêm địa chỉ nhận hàng Việt Nam (Tỉnh/Phường)", "Add Vietnam delivery address (Province/Ward)", hasAddress, "/account/addresses")
            };
            return new OnboardingChecklistDto(role, steps.All(x => x.Done), steps);
        }

        var sellerCount = (await _userManager.GetUsersInRoleAsync(AppRoles.Seller)).Count;
        var ownerSteps = new List<OnboardingStepDto>
        {
            new("seller_provisioned", "Tạo hoặc mời tài khoản Seller", "Provision or invite Seller account", sellerCount > 0, "/owner/sellers")
        };
        return new OnboardingChecklistDto(role, ownerSteps.All(x => x.Done), ownerSteps);
    }

    // --- Two-tier Vietnam Locality & Customer Addresses ---
    public async Task<IReadOnlyList<ProvinceDto>> GetProvincesAsync(string? search, CancellationToken ct)
    {
        var q = _db.LocalityProvinces.Where(p => p.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            q = q.Where(p => p.NameVi.ToLower().Contains(term) || p.NameEn.ToLower().Contains(term) || p.Code.ToLower().Contains(term));
        }
        return await q.OrderBy(p => p.NameVi).Select(p => new ProvinceDto(p.Code, p.NameVi, p.NameEn)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<WardDto>> GetWardsByProvinceAsync(string provinceCode, string? search, CancellationToken ct)
    {
        var q = _db.LocalityWards.Where(w => w.IsActive && w.ProvinceCode == provinceCode);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            q = q.Where(w => w.NameVi.ToLower().Contains(term) || w.NameEn.ToLower().Contains(term));
        }
        return await q.OrderBy(w => w.NameVi).Select(w => new WardDto(w.Code, w.ProvinceCode, w.NameVi, w.NameEn)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<CustomerAddressDto>> GetCustomerAddressesAsync(string customerId, CancellationToken ct)
    {
        var addresses = await _db.CustomerAddresses
            .Where(a => a.CustomerId == customerId)
            .OrderByDescending(a => a.IsDefault)
            .ThenByDescending(a => a.CreatedAtUtc)
            .ToListAsync(ct);

        var provinces = await _db.LocalityProvinces.ToDictionaryAsync(p => p.Code, p => p.NameVi, ct);
        var wards = await _db.LocalityWards.ToDictionaryAsync(w => w.Code, w => w.NameVi, ct);

        return addresses.Select(a => new CustomerAddressDto(
            a.Id,
            a.RecipientName,
            a.PhoneNumber,
            a.ProvinceCode,
            provinces.GetValueOrDefault(a.ProvinceCode, a.ProvinceCode),
            a.WardCode,
            wards.GetValueOrDefault(a.WardCode, a.WardCode),
            a.StreetLine,
            a.IsDefault)).ToList();
    }

    public async Task<CustomerAddressDto> AddCustomerAddressAsync(string customerId, UpsertCustomerAddressRequest req, CancellationToken ct)
    {
        var ward = await _db.LocalityWards
            .Include(w => w.Province)
            .FirstOrDefaultAsync(w => w.Code == req.WardCode && w.ProvinceCode == req.ProvinceCode && w.IsActive, ct);
        if (ward is null)
        {
            throw new DomainException("INVALID_LOCALITY", "Selected ward does not exist under the selected province (two-tier Vietnam locality required).");
        }

        if (req.IsDefault)
        {
            var existingDefaults = await _db.CustomerAddresses.Where(a => a.CustomerId == customerId && a.IsDefault).ToListAsync(ct);
            foreach (var d in existingDefaults) d.IsDefault = false;
        }

        var address = new CustomerAddress
        {
            CustomerId = customerId,
            RecipientName = req.RecipientName.Trim(),
            PhoneNumber = req.PhoneNumber.Trim(),
            ProvinceCode = req.ProvinceCode,
            WardCode = req.WardCode,
            StreetLine = req.StreetLine.Trim(),
            IsDefault = req.IsDefault || !await _db.CustomerAddresses.AnyAsync(a => a.CustomerId == customerId, ct)
        };
        _db.CustomerAddresses.Add(address);
        await _db.SaveChangesAsync(ct);

        return new CustomerAddressDto(
            address.Id,
            address.RecipientName,
            address.PhoneNumber,
            address.ProvinceCode,
            ward.Province.NameVi,
            address.WardCode,
            ward.NameVi,
            address.StreetLine,
            address.IsDefault);
    }

    public async Task DeleteCustomerAddressAsync(string customerId, Guid addressId, CancellationToken ct)
    {
        var addr = await _db.CustomerAddresses.FirstOrDefaultAsync(a => a.Id == addressId, ct)
            ?? throw new KeyNotFoundException("Address not found.");
        if (addr.CustomerId != customerId)
        {
            throw new UnauthorizedAccessException("Cannot delete another customer's address.");
        }
        _db.CustomerAddresses.Remove(addr);
        await _db.SaveChangesAsync(ct);
    }

    private Task RecordAuditAsync(string actorId, string role, string entityType, string entityId, string action, object details, CancellationToken ct)
    {
        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actorId,
            ActorRole = role,
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            DetailsJson = JsonSerializer.Serialize(details)
        });
        return Task.CompletedTask;
    }

    private static string HashToken(string rawToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

    private static UserProfileDto ToProfile(ApplicationUser user, IList<string> roles) =>
        new(user.Id, user.Email ?? "", user.FullName, user.PreferredLanguage, user.OnboardingCompleted, roles.ToList());

    private static StoreSettingsDto ToStoreSettingsDto(StoreSettings s) =>
        new(s.StoreNameVi, s.StoreNameEn, s.ContactPhone, s.ContactEmail, s.PickupAddressLine,
            s.PickupProvinceCode, s.PickupWardCode, s.IsStorePaused, s.CodEnabled, s.MaxCodAmountVnd,
            s.DefaultCatalogDepositPercent, s.MadeToOrderDepositPercent, s.CustomOrderDepositPercent,
            s.PaymentHoldMinutes, s.GlobalBackorderCapacityLimit, s.ManualAlternateCarrierEnabled,
            s.LoyaltyProgramEnabled, s.FreeAiAssistantEnabled, s.SellerOnboardingCompleted,
            s.PaymentProviderMode, s.PaymentProviderVerified, s.ShippingProviderMode, s.ShippingProviderVerified,
            s.EmailProviderMode, s.AiProviderMode, s.UpdatedAtUtc);
}
