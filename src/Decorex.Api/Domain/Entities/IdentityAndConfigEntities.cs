using Microsoft.AspNetCore.Identity;

namespace Decorex.Api.Domain.Entities;

public class ApplicationUser : IdentityUser
{
    public string FullName { get; set; } = string.Empty;
    public string PreferredLanguage { get; set; } = "vi";
    public bool IsActive { get; set; } = true;
    public bool OnboardingCompleted { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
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

    // Seller-owned commercial parameters (O01-O10 fenced here, never editable by Owner)
    public bool CodEnabled { get; set; }
    public long MaxCodAmountVnd { get; set; } = 2_000_000;
    public int DefaultCatalogDepositPercent { get; set; } = 0;
    public int MadeToOrderDepositPercent { get; set; } = 30;
    public int CustomOrderDepositPercent { get; set; } = 50;
    public int PaymentHoldMinutes { get; set; } = 30;
    public int GlobalBackorderCapacityLimit { get; set; } = 20;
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

public class LocalityProvince
{
    public string Code { get; set; } = string.Empty;
    public string NameVi { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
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
