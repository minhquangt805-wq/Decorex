using System.ComponentModel.DataAnnotations;
using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Contracts;

// --- Identity & Authentication ---
public sealed record RegisterCustomerRequest(
    [Required, EmailAddress] string Email,
    [Required, MinLength(8)] string Password,
    [Required, MinLength(2), MaxLength(120)] string FullName,
    string PreferredLanguage = "vi");

public sealed record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password,
    bool IssueCookie = true);

public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset ExpiresAtUtc,
    UserProfileDto User);

public sealed record UserProfileDto(
    string Id,
    string Email,
    string FullName,
    string PreferredLanguage,
    bool OnboardingCompleted,
    IReadOnlyList<string> Roles);

public sealed record UpdateProfileRequest(
    [Required, MinLength(2), MaxLength(120)] string FullName,
    [RegularExpression("^(vi|en)$")] string PreferredLanguage);

public sealed record ChangePasswordRequest(
    [Required] string CurrentPassword,
    [Required, MinLength(8)] string NewPassword);

public sealed record InviteSellerRequest(
    [Required, EmailAddress] string Email,
    [Required, MinLength(2), MaxLength(120)] string FullName);

public sealed record InviteSellerResponse(
    Guid InvitationId,
    string Email,
    string InvitationToken,
    DateTimeOffset ExpiresAtUtc);

public sealed record AcceptSellerInvitationRequest(
    [Required, EmailAddress] string Email,
    [Required] string Token,
    [Required, MinLength(8)] string Password);

public sealed record SellerAccountSummaryDto(
    string Id,
    string Email,
    string FullName,
    bool IsActive,
    bool OnboardingCompleted,
    DateTimeOffset CreatedAtUtc);

// --- Store Settings & Onboarding ---
public sealed record StoreSettingsDto(
    string StoreNameVi,
    string StoreNameEn,
    string? ContactPhone,
    string? ContactEmail,
    string? PickupAddressLine,
    string? PickupProvinceCode,
    string? PickupWardCode,
    bool IsStorePaused,
    bool CodEnabled,
    long MaxCodAmountVnd,
    int DefaultCatalogDepositPercent,
    int MadeToOrderDepositPercent,
    int CustomOrderDepositPercent,
    int PaymentHoldMinutes,
    int GlobalBackorderCapacityLimit,
    bool ManualAlternateCarrierEnabled,
    bool LoyaltyProgramEnabled,
    bool FreeAiAssistantEnabled,
    bool SellerOnboardingCompleted,
    string PaymentProviderMode,
    bool PaymentProviderVerified,
    string ShippingProviderMode,
    bool ShippingProviderVerified,
    string EmailProviderMode,
    string AiProviderMode,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpdateStoreSettingsRequest(
    [Required, MaxLength(160)] string StoreNameVi,
    [Required, MaxLength(160)] string StoreNameEn,
    string? ContactPhone,
    string? ContactEmail,
    string? PickupAddressLine,
    string? PickupProvinceCode,
    string? PickupWardCode,
    bool IsStorePaused,
    bool CodEnabled,
    [Range(0, 50_000_000)] long MaxCodAmountVnd,
    [Range(0, 100)] int DefaultCatalogDepositPercent,
    [Range(0, 100)] int MadeToOrderDepositPercent,
    [Range(0, 100)] int CustomOrderDepositPercent,
    [Range(5, 1440)] int PaymentHoldMinutes,
    [Range(0, 1000)] int GlobalBackorderCapacityLimit,
    bool ManualAlternateCarrierEnabled,
    bool LoyaltyProgramEnabled,
    bool FreeAiAssistantEnabled);

public sealed record OnboardingChecklistDto(
    string Role,
    bool Completed,
    IReadOnlyList<OnboardingStepDto> Steps);

public sealed record OnboardingStepDto(
    string Key,
    string LabelVi,
    string LabelEn,
    bool Done,
    string RemediationRoute);

// --- Structured Two-Tier Vietnam Locality & Customer Addresses ---
public sealed record ProvinceDto(string Code, string NameVi, string NameEn);
public sealed record WardDto(string Code, string ProvinceCode, string NameVi, string NameEn);

public sealed record CustomerAddressDto(
    Guid Id,
    string RecipientName,
    string PhoneNumber,
    string ProvinceCode,
    string ProvinceNameVi,
    string WardCode,
    string WardNameVi,
    string StreetLine,
    bool IsDefault);

public sealed record UpsertCustomerAddressRequest(
    [Required, MaxLength(120)] string RecipientName,
    [Required, MaxLength(20)] string PhoneNumber,
    [Required] string ProvinceCode,
    [Required] string WardCode,
    [Required, MaxLength(240)] string StreetLine,
    bool IsDefault);

// --- CMS, Policies & Audit ---
public sealed record CmsBlockDto(
    string Key,
    string TitleVi,
    string TitleEn,
    string BodyVi,
    string BodyEn,
    bool IsPublished,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpsertCmsBlockRequest(
    [Required, MaxLength(100)] string Key,
    [Required, MaxLength(200)] string TitleVi,
    [Required, MaxLength(200)] string TitleEn,
    [Required] string BodyVi,
    [Required] string BodyEn,
    bool IsPublished);

public sealed record PolicyDocumentDto(
    Guid Id,
    string Slug,
    PolicyAuthorityScope AuthorityScope,
    int CurrentVersionNumber,
    string TitleVi,
    string TitleEn,
    string ContentVi,
    string ContentEn,
    bool IsPublished,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpdatePolicyRequest(
    [Required, MaxLength(200)] string TitleVi,
    [Required, MaxLength(200)] string TitleEn,
    [Required] string ContentVi,
    [Required] string ContentEn,
    bool PublishNow);

public sealed record AuditEventDto(
    Guid Id,
    string ActorUserId,
    string ActorRole,
    string EntityType,
    string EntityId,
    string Action,
    string DetailsJson,
    DateTimeOffset OccurredAtUtc);
