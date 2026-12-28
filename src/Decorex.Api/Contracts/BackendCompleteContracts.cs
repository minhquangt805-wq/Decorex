using System.ComponentModel.DataAnnotations;
using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Contracts;

// --- Password Recovery (FR-01) ---
public sealed record ForgotPasswordRequest([Required, EmailAddress] string Email);
public sealed record ForgotPasswordResponse(bool Dispatched, string? DevResetToken);
public sealed record ResetPasswordRequest(
    [Required, EmailAddress] string Email,
    [Required] string ResetToken,
    [Required, MinLength(8)] string NewPassword);

// --- Cart Update & Guest Cart Merge (FR-12) ---
public sealed record UpdateCartItemQuantityRequest([Range(0, 100)] int Quantity);
public sealed record MergeCartRequest([Required] List<AddCartItemRequest> Items);

// --- Full Seller Catalog, Category, Occasion & PackingProfile CRUD (FR-03/04) ---
public sealed record UpdateProductRequest(
    [Required, MaxLength(200)] string NameVi,
    [Required, MaxLength(200)] string NameEn,
    [Required] string DescriptionVi,
    [Required] string DescriptionEn,
    [Required] Guid CategoryId,
    Guid? OccasionId,
    bool IsPublished,
    string? PrimaryImageUrl,
    List<Guid>? OccasionIds = null);

public sealed record UpsertCategoryRequest(
    [Required, MaxLength(100)] string Slug,
    [Required, MaxLength(120)] string NameVi,
    [Required, MaxLength(120)] string NameEn,
    bool IsActive = true);

public sealed record UpsertOccasionRequest(
    [Required, MaxLength(100)] string Slug,
    [Required, MaxLength(120)] string NameVi,
    [Required, MaxLength(120)] string NameEn,
    int DisplayOrder = 0,
    bool IsActive = true);

public sealed record PackingProfileDto(
    Guid Id,
    string Name,
    int WeightGrams,
    int LengthCm,
    int WidthCm,
    int HeightCm,
    bool CanShareParcel);

public sealed record UpsertPackingProfileRequest(
    [Required, MaxLength(120)] string Name,
    [Range(50, 50_000)] int WeightGrams,
    [Range(1, 200)] int LengthCm,
    [Range(1, 200)] int WidthCm,
    [Range(1, 200)] int HeightCm,
    bool CanShareParcel = true);

// --- Store Provider Readiness Check (FR-36) ---
public sealed record ProviderConnectionStatusDto(
    string PaymentProvider,
    bool PaymentIsSimulated,
    bool PaymentReady,
    string ShippingProvider,
    bool ShippingIsSimulated,
    bool ShippingReady,
    bool EmailIsSimulated,
    string AiProvider,
    bool AiIsSimulated, bool EmailReady = false, bool AiReady = false);

// --- Order Item Preparation (B07), Payments History & Q06 Delay Proposal ---
public sealed record UpdateItemPreparationRequest(ItemPreparationStatus Status);

public sealed record ProposeDeadlineDelayRequest(
    [Required] DateOnly ProposedNewDeadline,
    [Required, MaxLength(600)] string Reason);

public sealed record RespondDeadlineDelayRequest(
    bool AcceptDelay,
    string? CustomerNotes);

public sealed record PaymentTransactionDto(
    Guid Id,
    Guid? OrderId,
    string ProviderName,
    string ProviderTransactionId,
    string PaymentReference,
    long AmountVnd,
    PaymentTransactionStatus Status,
    bool IsSimulated,
    DateTimeOffset ReceivedAtUtc,
    Guid? ParentPaymentTransactionId = null);

// --- Review Summary & Moderation (B13 / FR-24) ---
public sealed record ProductReviewSummaryDto(
    Guid ProductId,
    double AverageRating,
    int TotalReviews,
    IReadOnlyDictionary<int, int> StarDistribution);

public sealed record ReviewReportDto(
    Guid Id,
    Guid ReviewId,
    string ReportedByUserId,
    string Reason,
    bool Resolved,
    DateTimeOffset CreatedAtUtc);

public sealed record SetReviewVisibilityRequest(bool IsHidden);

// --- Voucher Update (FR-25) ---
public sealed record UpdateVoucherRequest(
    [Required, MaxLength(160)] string TitleVi,
    [Required, MaxLength(160)] string TitleEn,
    [Range(0, 100_000_000)] long MinOrderSubtotalVnd,
    [Range(1, 100_000)] int UsageLimit,
    string? RequiredTierCode,
    bool IsActive,
    DateTimeOffset ExpiresAtUtc);
