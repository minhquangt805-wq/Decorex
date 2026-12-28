using Microsoft.AspNetCore.Identity;

namespace Decorex.Api.Domain.Entities;

public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;
    public string PreferredLanguage { get; set; } = "vi";
    public bool IsActive { get; set; } = true;
    public bool OnboardingCompleted { get; set; }
    public Guid? AvatarMediaId { get; set; }
    public bool MarketingOptIn { get; set; }
    // Optional transactional notifications are independent of marketing consent.
    public bool TransactionalEmailOptIn { get; set; }
    public bool LeaderboardPublicConsent { get; set; }
    public string? LeaderboardDisplayName { get; set; }
    public bool MfaEnabled { get; set; }
    public string? MfaSecretProtected { get; set; }
    public string? MfaPendingSecretProtected { get; set; }
    public string? MfaRecoveryCodeHashesJson { get; set; }
    // P0 #4: Owner-assigned privileged integration capability (without giving Owner commercial rights) & safe account closure
    public bool CanManageProviderIntegrations { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class UserSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public string DeviceLabel { get; set; } = "WebClient";
    public string AuthMethod { get; set; } = "Jwt";
    public bool IsRevoked { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSeenAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class EmailVerificationToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Purpose { get; set; } = "Registration";
    public string CodeSalt { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; } = 5;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset LastSentAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ConsumedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class PolicyAcceptanceRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string UserId { get; set; } = string.Empty;
    public Guid PolicyDocumentId { get; set; }
    public Guid PolicyVersionId { get; set; }
    public string PolicySlug { get; set; } = string.Empty;
    public int VersionNumber { get; set; }
    public string ContentHashSha256 { get; set; } = string.Empty;
    public string Language { get; set; } = "vi";
    public string Context { get; set; } = "Registration";
    public DateTimeOffset AcceptedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class SellerInvitation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public string InvitedByOwnerId { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class StoreSettings
{
    public int Id { get; set; } = 1;
    public string StoreNameVi { get; set; } = string.Empty;
    public string StoreNameEn { get; set; } = string.Empty;
    public string? ContactPhone { get; set; }
    public string? ContactEmail { get; set; }
    public string? PickupAddressLine { get; set; }
    public string? PickupProvinceCode { get; set; }
    public string? PickupWardCode { get; set; }
    public bool IsStorePaused { get; set; }

    // Branding & Contact (B14 / C18 / G33)
    public string? LogoMediaUrl { get; set; }
    public string? FaviconMediaUrl { get; set; }
    public string? TaglineVi { get; set; }
    public string? TaglineEn { get; set; }
    public string? SocialFacebookUrl { get; set; }
    public string? SocialZaloUrl { get; set; }
    public string? SocialInstagramUrl { get; set; }
    public string? SocialTiktokUrl { get; set; }
    public string? SupportHoursJson { get; set; }

    // Seller-owned commercial parameters (O01-O10 fenced here, never editable by Owner)
    public bool CodEnabled { get; set; }
    public bool CodAllowedForStocked { get; set; } = true;
    public bool CodAllowedForMadeToOrder { get; set; } = true;
    public bool CodAllowedForCustom { get; set; } = false;
    public long MaxCodAmountVnd { get; set; } = 2_000_000;
    public Domain.Enums.DepositCalculationMode CatalogDepositMode { get; set; } = Domain.Enums.DepositCalculationMode.Percentage;
    public int DefaultCatalogDepositPercent { get; set; } = 0;
    public long DefaultCatalogDepositFixedVnd { get; set; } = 0;
    public Domain.Enums.DepositCalculationMode MadeToOrderDepositMode { get; set; } = Domain.Enums.DepositCalculationMode.Percentage;
    public int MadeToOrderDepositPercent { get; set; } = 30;
    public long MadeToOrderDepositFixedVnd { get; set; } = 0;
    public int CustomOrderDepositPercent { get; set; } = 50;
    // Technical Dev-fixed hold TTL (15 min per Gate S approval; NOT Seller-writable!)
    public int PaymentHoldMinutes { get; set; } = 15;
    public int GlobalBackorderCapacityLimit { get; set; } = 20;
    public int SettingsVersion { get; set; } = 1;
    public bool ManualAlternateCarrierEnabled { get; set; }
    public bool LoyaltyProgramEnabled { get; set; } = true;
    public bool FreeAiAssistantEnabled { get; set; }
    public bool SellerOnboardingCompleted { get; set; }

    // Provider readiness statuses (no plaintext secrets stored here)
    public string PaymentProviderMode { get; set; } = "LocalSimulation";
    public bool PaymentProviderVerified { get; set; }
    public string ShippingProviderMode { get; set; } = "LocalSimulation";
    public bool ShippingProviderVerified { get; set; }
    public string EmailProviderMode { get; set; } = "LocalSimulation";
    public string AiProviderMode { get; set; } = "Disabled";

    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? UpdatedByUserId { get; set; }
}

public class LocalityCatalogMeta
{
    public int Id { get; set; } = 1;
    public string Version { get; set; } = "2025.07-qh15-v1";
    public string SourceName { get; set; } = "Resolution 202/2025/QH15 (34-Province Two-Tier Reference)";
    public string ChecksumSha256 { get; set; } = string.Empty;
    public int ProvinceCount { get; set; }
    public int WardCount { get; set; }
    public DateTimeOffset ImportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class LocalityProvince
{
    public string Code { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? UnitType { get; set; }
    public string NormalizedName { get; set; } = string.Empty;
    public bool IsOfficial { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public int CatalogVersion { get; set; } = 1;
    public List<LocalityWard> Wards { get; set; } = new();
}

public class LocalityWard
{
    public string Code { get; set; } = string.Empty;
    public string ProvinceCode { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? UnitType { get; set; }
    public string NormalizedName { get; set; } = string.Empty;
    public bool IsOfficial { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public int CatalogVersion { get; set; } = 1;
    public LocalityProvince Province { get; set; } = null!;
}

public class ProviderLocalityMapping
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ProviderName { get; set; } = "GHN";
    public string ProvinceCode { get; set; } = string.Empty;
    public string WardCode { get; set; } = string.Empty;
    public string ExternalProvinceId { get; set; } = string.Empty;
    public string ExternalDistrictId { get; set; } = string.Empty;
    public string ExternalWardCode { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset VerifiedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CustomerAddress
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CustomerId { get; set; } = string.Empty;
    public string RecipientName { get; set; } = string.Empty;
    public string PhoneNumber { get; set; } = string.Empty;
    public string ProvinceCode { get; set; } = string.Empty;
    public string WardCode { get; set; } = string.Empty;
    public string StreetLine { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class AuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ActorUserId { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string EntityId { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string DetailsJson { get; set; } = "{}";
    public DateTimeOffset OccurredAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
