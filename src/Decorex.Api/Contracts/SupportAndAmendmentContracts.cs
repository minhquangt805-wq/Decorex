using System.ComponentModel.DataAnnotations;
using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Contracts;

// --- Support Chat (C01 / C45 / G16: Auth required, immutable, cursor 50, up to 10 private images, Owner blocked) ---
public sealed record SendSupportMessageRequest(
    [Required, MaxLength(4000)] string Body,
    List<Guid>? AttachmentMediaIds = null,
    [MaxLength(100)] string? ClientMessageId = null,
    Guid? RelatedOrderId = null,
    Guid? RelatedCustomRequestId = null,
    Guid? RelatedAfterSalesCaseId = null);

public sealed record SupportMessageDto(
    Guid Id,
    Guid ConversationId,
    string SenderUserId,
    string SenderRole,
    string Body,
    IReadOnlyList<Guid> AttachmentMediaIds,
    string? ClientMessageId,
    Guid? RelatedOrderId,
    Guid? RelatedCustomRequestId,
    Guid? RelatedAfterSalesCaseId,
    bool IsFromAiEscalation,
    DateTimeOffset SentAtUtc);

public sealed record SupportConversationDto(
    Guid Id,
    string CustomerId,
    string CustomerName,
    SupportThreadStatus Status,
    DateTimeOffset? CustomerLastReadAtUtc,
    DateTimeOffset? SellerLastReadAtUtc,
    DateTimeOffset LastMessageAtUtc,
    int UnreadCount);

public sealed record SupportMessagePageDto(
    Guid ConversationId,
    IReadOnlyList<SupportMessageDto> Messages,
    DateTimeOffset? NextCursorBeforeUtc,
    bool HasMore);

public sealed record EscalateAiToSellerRequest(
    [Required] bool ConsentToShareTranscript,
    [Required, MaxLength(4000)] string SelectedTranscriptSummary,
    [MaxLength(1000)] string? CustomerNote = null,
    [MaxLength(100)] string? ClientMessageId = null,
    List<Guid>? SelectedAttachmentMediaIds = null,
    Guid? RelatedOrderId = null,
    Guid? RelatedCustomRequestId = null,
    Guid? RelatedAfterSalesCaseId = null);

public sealed record SellerUnifiedInboxItemDto(
    string ThreadType, // "Support" | "CustomDesign"
    Guid ThreadId,
    string CustomerId,
    string CustomerName,
    string Title,
    string BusinessStatus,
    string? LastMessagePreview,
    DateTimeOffset LastMessageAtUtc,
    int UnreadCount);

// --- Custom Design Post-Deposit Amendments (C46-C51 / G17-G18) ---
public sealed record ProposeCustomAmendmentRequest(
    [Required, MaxLength(1000)] string Summary,
    [Range(-100_000_000, 100_000_000)] long PriceDeltaVnd,
    [Range(-100_000_000, 100_000_000)] long DepositDeltaVnd,
    [Range(1, 180)] int? NewLeadTimeDays = null,
    DateOnly? NewTargetDeadline = null);

public sealed record RespondCustomAmendmentRequest(
    bool Accept,
    [MaxLength(1000)] string? CustomerNotes = null);

public sealed record CustomAmendmentDto(
    Guid Id,
    Guid CustomRequestId,
    int VersionNumber,
    string Summary,
    long PriceDeltaVnd,
    long DepositDeltaVnd,
    int? NewLeadTimeDays,
    DateOnly? NewTargetDeadline,
    AmendmentProposalStatus Status,
    string ProposedBySellerId,
    string? CustomerNotes,
    DateTimeOffset? RespondedAtUtc,
    DateTimeOffset CreatedAtUtc);
