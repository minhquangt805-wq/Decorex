using System.ComponentModel.DataAnnotations;
using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Contracts;

// --- Identity & Authentication ---
public sealed record AcceptedPolicyInput(
    [Required] string Slug,
    [Range(1, int.MaxValue)] int VersionNumber);

public sealed record RegisterCustomerRequest(
    [Required, EmailAddress] string Email,
    [Required, MinLength(8)] string Password,
    [Required, MinLength(2), MaxLength(120)] string FullName,
    string PreferredLanguage = "vi",
    IReadOnlyList<AcceptedPolicyInput>? AcceptedPolicies = null);

public sealed record RegisterCustomerResponse(
    string UserId,
    string Email,
    bool EmailVerificationRequired,
    DateTimeOffset OtpExpiresAtUtc,
    string? DevVerificationOtp);

public sealed record VerifyEmailRequest(
    [Required, EmailAddress] string Email,
    [Required, StringLength(6, MinimumLength = 6)] string Code,
    bool IssueCookie = true);

public sealed record ResendVerificationRequest(
    [Required, EmailAddress] string Email);

public sealed record ResendVerificationResponse(
    bool Sent,
    DateTimeOffset? OtpExpiresAtUtc,
    DateTimeOffset? NextResendAtUtc,
    string? DevVerificationOtp);

public sealed record RequestPasswordResetOtpRequest([Required, EmailAddress] string Email);
public sealed record RequestPasswordResetOtpResponse(bool Sent, DateTimeOffset OtpExpiresAtUtc, DateTimeOffset NextResendAtUtc, string? DevOtp = null);
public sealed record VerifyPasswordResetOtpRequest([Required, EmailAddress] string Email,
    [Required, RegularExpression("^[0-9]{6}$")] string Code);
public sealed record VerifyPasswordResetOtpResponse(string ResetToken, DateTimeOffset ExpiresAtUtc);
public sealed record CompletePasswordResetOtpRequest([Required, EmailAddress] string Email, [Required, MaxLength(8192)] string ResetToken,
    [Required, MinLength(8)] string NewPassword);

public sealed record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password,
    bool IssueCookie = true,
    string? TotpCode = null,
    string? RecoveryCode = null);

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
    IReadOnlyList<string> Roles,
    string? PhoneNumber = null,
    Guid? AvatarMediaId = null,
    string? AvatarUrl = null,
    bool EmailConfirmed = true,
    bool MarketingOptIn = false,
    bool LeaderboardPublicConsent = false,
    string? LeaderboardDisplayName = null,
    bool MfaEnabled = false,
    bool TransactionalEmailOptIn = false);

public sealed record UpdateProfileRequest(
    [Required, MinLength(2), MaxLength(120)] string FullName,
    [RegularExpression("^(vi|en)$")] string PreferredLanguage,
    [MaxLength(20)] string? PhoneNumber = null,
    Guid? AvatarMediaId = null,
    bool? MarketingOptIn = null,
    bool? LeaderboardPublicConsent = null,
    [MaxLength(80)] string? LeaderboardDisplayName = null,
    bool? TransactionalEmailOptIn = null);

public sealed record ChangePasswordRequest(
    [Required] string CurrentPassword,
    [Required, MinLength(8)] string NewPassword);

public sealed record MfaSetupRequest(
    [Required] string CurrentPassword,
    string? CurrentTotpCode = null);

public sealed record MfaSetupResponse(
    string SharedSecret,
    string OtpAuthUri);

public sealed record MfaConfirmRequest(
    [Required, StringLength(6, MinimumLength = 6)] string Code);

public sealed record MfaConfirmResponse(
    IReadOnlyList<string> RecoveryCodes);

public sealed record MfaDisableRequest(
    [Required] string Password,
    string? Code = null,
    string? RecoveryCode = null);

public sealed record InviteSellerRequest(
    [Required, EmailAddress] string Email,
    [Required, MinLength(2), MaxLength(120)] string FullName);

public sealed record InviteSellerResponse(
    Guid InvitationId,
    string Email,
    string? InvitationToken,
    DateTimeOffset ExpiresAtUtc);

public sealed record SellerInvitationSummaryDto(
    Guid InvitationId,
    string Email,
    string FullName,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? AcceptedAtUtc,
    DateTimeOffset? RevokedAtUtc,
    string Status);

public sealed record AcceptSellerInvitationRequest(
    [Required, EmailAddress] string Email,
    [Required] string Token,
    [Required, MinLength(8)] string Password,
    bool IssueCookie = false);

public sealed record SellerAccountSummaryDto(
    string Id,
    string Email,
    string FullName,
    bool IsActive,
    bool OnboardingCompleted,
    DateTimeOffset CreatedAtUtc,
    bool CanManageProviderIntegrations = false);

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
    DateTimeOffset UpdatedAtUtc,
    string? LogoMediaUrl = null,
    string? FaviconMediaUrl = null,
    string? TaglineVi = null,
    string? TaglineEn = null,
    string? FacebookUrl = null,
    string? InstagramUrl = null,
    string? TikTokUrl = null,
    string? ZaloUrl = null,
    string? SupportHoursJson = null,
    bool CodAllowedForStocked = true,
    bool CodAllowedForMadeToOrder = true,
    bool CodAllowedForCustom = false,
    DepositCalculationMode CatalogDepositMode = DepositCalculationMode.Percentage,
    long DefaultCatalogDepositFixedVnd = 0,
    DepositCalculationMode MadeToOrderDepositMode = DepositCalculationMode.Percentage,
    long MadeToOrderDepositFixedVnd = 0,
    int SettingsVersion = 1);

/// <summary>
/// Note (C44 / Gate S): PaymentHoldMinutes is a Dev-fixed technical constant (15 minutes)
/// and is intentionally NOT writable by Seller in this request contract.
/// </summary>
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
    [Range(0, 1000)] int GlobalBackorderCapacityLimit,
    bool ManualAlternateCarrierEnabled,
    bool LoyaltyProgramEnabled,
    bool FreeAiAssistantEnabled,
    string? LogoMediaUrl = null,
    string? FaviconMediaUrl = null,
    [MaxLength(200)] string? TaglineVi = null,
    [MaxLength(200)] string? TaglineEn = null,
    string? FacebookUrl = null,
    string? InstagramUrl = null,
    string? TikTokUrl = null,
    string? ZaloUrl = null,
    string? SupportHoursJson = null,
    bool? CodAllowedForStocked = null,
    bool? CodAllowedForMadeToOrder = null,
    bool? CodAllowedForCustom = null,
    DepositCalculationMode? CatalogDepositMode = null,
    [Range(0, 50_000_000)] long? DefaultCatalogDepositFixedVnd = null,
    DepositCalculationMode? MadeToOrderDepositMode = null,
    [Range(0, 50_000_000)] long? MadeToOrderDepositFixedVnd = null,
    int? ExpectedSettingsVersion = null);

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

public sealed record LocalityCatalogMetaDto(
    string DatasetVersion,
    string ChecksumSha256,
    int ProvinceCount,
    int WardCount,
    DateTimeOffset LastSyncedAtUtc);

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
    DateTimeOffset UpdatedAtUtc, int CurrentVersionNumber = 0, int PublishedVersionNumber = 0, DateTimeOffset? EffectiveAtUtc = null);

public sealed record UpsertCmsBlockRequest(
    [Required, MaxLength(100)] string Key,
    [Required, MaxLength(200)] string TitleVi,
    [Required, MaxLength(200)] string TitleEn,
    [Required] string BodyVi,
    [Required] string BodyEn,
    bool IsPublished, DateTimeOffset? EffectiveAtUtc = null, bool UnpublishNow = false);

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
    DateTimeOffset UpdatedAtUtc,
    int PublishedVersionNumber = 0,
    bool RequiredForRegistration = false,
    string ContentHashSha256 = "",
    DateTimeOffset? EffectiveAtUtc = null,
    bool RequiresReacceptance = false);

public sealed record RegistrationPolicyItemDto(
    Guid PolicyDocumentId,
    Guid PolicyVersionId,
    string Slug,
    int VersionNumber,
    string ContentHashSha256,
    string TitleVi,
    string TitleEn,
    string ContentVi,
    string ContentEn);

public sealed record UpdatePolicyRequest(
    [Required, MaxLength(200)] string TitleVi,
    [Required, MaxLength(200)] string TitleEn,
    [Required] string ContentVi,
    [Required] string ContentEn,
    bool PublishNow,
    DateTimeOffset? EffectiveAtUtc = null,
    bool RequiresReacceptance = false);

public sealed record AcceptPolicyVersionRequest([Range(1, int.MaxValue)] int VersionNumber,
    [Required, MaxLength(64)] string ContentHashSha256, [RegularExpression("^(vi|en)$")] string Language = "vi");

public sealed record AuditEventDto(
    Guid Id,
    string ActorUserId,
    string ActorRole,
    string EntityType,
    string EntityId,
    string Action,
    string DetailsJson,
    DateTimeOffset OccurredAtUtc);

// --- P0 #4: Per-Device Sessions, CSRF, Email Change, Account Closure & Privileged Integration Capability ---
public sealed record CsrfTokenResponse(string Token, string HeaderName);

public sealed record UserSessionDto(
    Guid SessionId,
    string DeviceLabel,
    string AuthMethod,
    bool IsCurrent,
    bool IsRevoked,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc);

public sealed record RequestEmailChangeRequest(
    [Required] string CurrentPassword,
    [Required, EmailAddress] string NewEmail,
    string? TotpCode = null);

public sealed record RequestEmailChangeResponse(
    string PendingNewEmail,
    DateTimeOffset OtpExpiresAtUtc,
    string? DevVerificationOtp);

public sealed record ConfirmEmailChangeRequest(
    [Required, EmailAddress] string NewEmail,
    [Required, StringLength(6, MinimumLength = 6)] string Code,
    bool IssueCookie = false);

public sealed record CloseAccountRequest(
    [Required] string CurrentPassword,
    [Required, MaxLength(500)] string Reason,
    string? TotpCode = null);

public sealed record UpdateSellerCapabilitiesRequest(
    bool CanManageProviderIntegrations,
    [MaxLength(500)] string? Reason = null);

public sealed record SellerCapabilitiesDto(
    string SellerUserId,
    string Email,
    bool CanManageProviderIntegrations);

public sealed record RotateProviderConfigRequest(
    [Required, MaxLength(50)] string ProviderType,
    [Required, MaxLength(50)] string TargetMode,
    [MaxLength(200)] string? ConfigurationReference = null,
    string? TotpCode = null);

public sealed record RotateProviderConfigResponse(
    string ProviderType,
    string ActiveMode,
    bool Verified,
    DateTimeOffset UpdatedAtUtc);
