using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Hubs;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed class SupportChatService
{
    public const int MaxAttachmentsPerMessage = 10;
    public const int DefaultCursorPageSize = 50;

    private readonly AppDbContext _db;
    private readonly IHubContext<CommerceHub> _hub;

    public SupportChatService(AppDbContext db, IHubContext<CommerceHub> hub)
    {
        _db = db;
        _hub = hub;
    }

    public async Task<SupportConversationDto> GetOrCreateMySupportConversationAsync(string customerId, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        var userLock = BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"support-customer:{customerId}")), 0);
        await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({userLock});", ct);
        var conv = await _db.SupportConversations.FirstOrDefaultAsync(c => c.CustomerId == customerId, ct);
        if (conv is null)
        {
            conv = new SupportConversation { CustomerId = customerId };
            _db.SupportConversations.Add(conv);
            await _db.SaveChangesAsync(ct);
        }

        var user = await _db.Users.FindAsync(new object[] { customerId }, ct);
        var unread = await _db.SupportMessages.CountAsync(
            m => m.ConversationId == conv.Id && m.SenderRole == AppRoles.Seller &&
                 (!conv.CustomerLastReadAtUtc.HasValue || m.SentAtUtc > conv.CustomerLastReadAtUtc.Value), ct);

        await tx.CommitAsync(ct);
        return new SupportConversationDto(conv.Id, conv.CustomerId, user?.FullName ?? "Customer",
            conv.Status, conv.CustomerLastReadAtUtc, conv.SellerLastReadAtUtc, conv.LastMessageAtUtc, unread);
    }

    public async Task<SupportMessagePageDto> GetMessagesAsync(
        Guid conversationId, string userId, string role, DateTimeOffset? beforeUtc, int limit, CancellationToken ct)
    {
        var conv = await LoadAuthorizedConversationAsync(conversationId, userId, role, ct);
        var pageSize = Math.Clamp(limit <= 0 ? DefaultCursorPageSize : limit, 1, 50);

        var q = _db.SupportMessages.Where(m => m.ConversationId == conv.Id);
        if (beforeUtc.HasValue)
        {
            q = q.Where(m => m.SentAtUtc < beforeUtc.Value);
        }

        var rows = await q.OrderByDescending(m => m.SentAtUtc).Take(pageSize + 1).ToListAsync(ct);
        var hasMore = rows.Count > pageSize;
        var page = rows.Take(pageSize).OrderBy(m => m.SentAtUtc).ToList();
        var nextCursor = hasMore ? page.FirstOrDefault()?.SentAtUtc : null;

        return new SupportMessagePageDto(conv.Id, page.Select(ToMessageDto).ToList(), nextCursor, hasMore);
    }

    public async Task<SupportMessageDto> SendMessageAsync(
        Guid conversationId, string userId, string role, SendSupportMessageRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireThreadLockAsync(conversationId, ct);
        var conv = await LoadAuthorizedConversationAsync(conversationId, userId, role, ct);

        // Client idempotency check
        if (!string.IsNullOrWhiteSpace(req.ClientMessageId))
        {
            var existing = await _db.SupportMessages.FirstOrDefaultAsync(
                m => m.ConversationId == conv.Id && m.ClientMessageId == req.ClientMessageId.Trim(), ct);
            if (existing is not null)
            {
                var expected = (req.AttachmentMediaIds ?? new List<Guid>()).Distinct().OrderBy(x => x).ToList();
                if (existing.SenderUserId != userId || existing.Body != req.Body.Trim() || !ToMessageDto(existing).AttachmentMediaIds.OrderBy(x => x).SequenceEqual(expected) ||
                    existing.RelatedOrderId != req.RelatedOrderId || existing.RelatedCustomRequestId != req.RelatedCustomRequestId || existing.RelatedAfterSalesCaseId != req.RelatedAfterSalesCaseId)
                    throw new DomainException("CLIENT_MESSAGE_ID_CONFLICT", "Message ID already identifies a different committed message.", StatusCodes.Status409Conflict);
                return ToMessageDto(existing);
            }
        }

        var attachments = (req.AttachmentMediaIds ?? new List<Guid>()).Distinct().ToList();
        if (attachments.Count > MaxAttachmentsPerMessage) throw new DomainException("TOO_MANY_ATTACHMENTS", "At most 10 images per message.");
        await PrivateMediaBinding.BindAsync(_db, attachments, userId, conv.Id, MediaAccessScope.PrivateSupportChat, true, ct);
        var now = DateTimeOffset.UtcNow;
        var msg = new SupportMessage
        {
            ConversationId = conv.Id,
            SenderUserId = userId,
            SenderRole = role,
            Body = req.Body.Trim(),
            AttachmentMediaIdsJson = attachments.Count == 0 ? null : JsonSerializer.Serialize(attachments),
            ClientMessageId = string.IsNullOrWhiteSpace(req.ClientMessageId) ? null : req.ClientMessageId.Trim(),
            RelatedOrderId = req.RelatedOrderId,
            RelatedCustomRequestId = req.RelatedCustomRequestId,
            RelatedAfterSalesCaseId = req.RelatedAfterSalesCaseId,
            SentAtUtc = now
        };
        _db.SupportMessages.Add(msg);
        conv.LastMessageAtUtc = now;
        conv.UpdatedAtUtc = now;
        if (role == AppRoles.Customer) conv.CustomerLastReadAtUtc = now;
        else if (role == AppRoles.Seller) conv.SellerLastReadAtUtc = now;

        await CommerceNotifications.ToCounterpartyAsync(_db, role, conv.CustomerId, "N04", msg.Id.ToString(),
            "SupportConversation", conv.Id.ToString(), $"/account/support/{conv.Id}", $"/seller/support/{conv.Id}",
            "Tin nhắn hỗ trợ mới", "New support message", CommerceNotifications.EmailMode.Optional, ct);
        // Commit source and durable notification together BEFORE SignalR dispatch (C45 / G16)
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var dto = ToMessageDto(msg);
        await _hub.Clients.Group($"support:{conv.Id}").SendAsync("SupportMessageReceived", dto, ct);
        return dto;
    }

    public async Task MarkReadAsync(Guid conversationId, string userId, string role, CancellationToken ct)
    {
        var conv = await LoadAuthorizedConversationAsync(conversationId, userId, role, ct);
        var now = DateTimeOffset.UtcNow;
        if (role == AppRoles.Customer) conv.CustomerLastReadAtUtc = now;
        else if (role == AppRoles.Seller) conv.SellerLastReadAtUtc = now;
        await _db.SaveChangesAsync(ct);
    }

    public async Task<SupportConversationDto> SetConversationStatusAsync(Guid conversationId, string userId, string role, SupportThreadStatus newStatus, CancellationToken ct)
    {
        var conv = await LoadAuthorizedConversationAsync(conversationId, userId, role, ct);
        conv.Status = newStatus;
        conv.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        var unread = await _db.SupportMessages.CountAsync(m =>
            m.ConversationId == conv.Id &&
            (role == AppRoles.Seller ? m.SenderRole == AppRoles.Customer && (!conv.SellerLastReadAtUtc.HasValue || m.SentAtUtc > conv.SellerLastReadAtUtc.Value)
                                     : m.SenderRole == AppRoles.Seller && (!conv.CustomerLastReadAtUtc.HasValue || m.SentAtUtc > conv.CustomerLastReadAtUtc.Value)), ct);
        var customerName = await _db.Users.Where(u => u.Id == conv.CustomerId).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? "Customer";
        return new SupportConversationDto(conv.Id, conv.CustomerId, customerName, conv.Status, conv.CustomerLastReadAtUtc, conv.SellerLastReadAtUtc, conv.LastMessageAtUtc, unread);
    }

    public async Task<SupportMessageDto> EscalateFromAiAsync(string customerId, EscalateAiToSellerRequest req, CancellationToken ct)
    {
        if (!req.ConsentToShareTranscript)
        {
            throw new DomainException("ESCALATION_CONSENT_REQUIRED",
                "Customer consent is required before sharing AI chat summary with the Seller (C01).",
                StatusCodes.Status400BadRequest);
        }

        var convDto = await GetOrCreateMySupportConversationAsync(customerId, ct);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await AcquireThreadLockAsync(convDto.Id, ct);
        var conv = await _db.SupportConversations.FindAsync(new object[] { convDto.Id }, ct)!;

        if (!string.IsNullOrWhiteSpace(req.ClientMessageId))
        {
            var existing = await _db.SupportMessages.FirstOrDefaultAsync(
                m => m.ConversationId == conv!.Id && m.ClientMessageId == req.ClientMessageId.Trim(), ct);
            if (existing is not null) return ToMessageDto(existing);
        }

        var now = DateTimeOffset.UtcNow;
        var body = string.IsNullOrWhiteSpace(req.CustomerNote)
            ? $"[AI Escalation Summary]\n{req.SelectedTranscriptSummary.Trim()}"
            : $"[AI Escalation Summary]\n{req.SelectedTranscriptSummary.Trim()}\n\n[Customer Note]\n{req.CustomerNote.Trim()}";

        var msg = new SupportMessage
        {
            ConversationId = conv!.Id,
            SenderUserId = customerId,
            SenderRole = AppRoles.Customer,
            Body = body,
            ClientMessageId = string.IsNullOrWhiteSpace(req.ClientMessageId) ? null : req.ClientMessageId.Trim(),
            IsFromAiEscalation = true,
            SentAtUtc = now
        };
        _db.SupportMessages.Add(msg);
        conv.LastMessageAtUtc = now;
        conv.UpdatedAtUtc = now;
        conv.CustomerLastReadAtUtc = now;
        await CommerceNotifications.ToCounterpartyAsync(_db, AppRoles.Customer, customerId, "N04", msg.Id.ToString(),
            "SupportConversation", conv.Id.ToString(), $"/account/support/{conv.Id}", $"/seller/support/{conv.Id}",
            "Khách hàng cần hỗ trợ", "Customer requested support", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var dto = ToMessageDto(msg);
        await _hub.Clients.Group($"support:{conv.Id}").SendAsync("SupportMessageReceived", dto, ct);
        return dto;
    }

    /// <summary>
    /// Seller Unified Inbox (C45): Strictly read-only aggregation of Support & Custom threads.
    /// Never mutates any business state.
    /// </summary>
    public async Task<IReadOnlyList<SellerUnifiedInboxItemDto>> GetSellerUnifiedInboxAsync(CancellationToken ct)
    {
        // Bounded SQL projections (A-P1-7 / NFR-03): never eager-load unbounded message history across all threads!
        var supportRows = await _db.SupportConversations
            .OrderByDescending(c => c.LastMessageAtUtc)
            .Take(100)
            .Select(c => new
            {
                c.Id,
                c.CustomerId,
                c.Status,
                c.LastMessageAtUtc,
                LastBody = _db.SupportMessages
                    .Where(m => m.ConversationId == c.Id)
                    .OrderByDescending(m => m.SentAtUtc)
                    .Select(m => m.Body)
                    .FirstOrDefault(),
                LastSentAtUtc = _db.SupportMessages
                    .Where(m => m.ConversationId == c.Id)
                    .OrderByDescending(m => m.SentAtUtc)
                    .Select(m => (DateTimeOffset?)m.SentAtUtc)
                    .FirstOrDefault(),
                UnreadCount = _db.SupportMessages.Count(m =>
                    m.ConversationId == c.Id &&
                    m.SenderRole == AppRoles.Customer &&
                    (!c.SellerLastReadAtUtc.HasValue || m.SentAtUtc > c.SellerLastReadAtUtc.Value))
            })
            .ToListAsync(ct);

        var customRows = await _db.CustomDesignRequests
            .OrderByDescending(r => r.UpdatedAtUtc)
            .Take(100)
            .Select(r => new
            {
                r.Id,
                r.CustomerId,
                r.Title,
                r.Status,
                r.UpdatedAtUtc,
                LastBody = _db.CustomDesignMessages
                    .Where(m => m.CustomRequestId == r.Id)
                    .OrderByDescending(m => m.SentAtUtc)
                    .Select(m => m.Body)
                    .FirstOrDefault(),
                LastSentAtUtc = _db.CustomDesignMessages
                    .Where(m => m.CustomRequestId == r.Id)
                    .OrderByDescending(m => m.SentAtUtc)
                    .Select(m => (DateTimeOffset?)m.SentAtUtc)
                    .FirstOrDefault(),
                UnreadCount = _db.CustomDesignMessages.Count(m =>
                    m.CustomRequestId == r.Id &&
                    m.SenderRole == AppRoles.Customer &&
                    (!r.SellerLastReadAtUtc.HasValue || m.SentAtUtc > r.SellerLastReadAtUtc.Value))
            })
            .ToListAsync(ct);

        var customerIds = supportRows.Select(c => c.CustomerId)
            .Concat(customRows.Select(r => r.CustomerId))
            .Distinct().ToList();
        var names = await _db.Users.Where(u => customerIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var items = new List<SellerUnifiedInboxItemDto>();

        foreach (var c in supportRows)
        {
            items.Add(new SellerUnifiedInboxItemDto(
                "Support", c.Id, c.CustomerId, names.GetValueOrDefault(c.CustomerId, "Customer"),
                "Customer Support Thread", c.Status.ToString(),
                c.LastBody is not null && c.LastBody.Length > 120 ? c.LastBody[..120] : c.LastBody,
                c.LastSentAtUtc ?? c.LastMessageAtUtc, c.UnreadCount));
        }

        foreach (var r in customRows)
        {
            items.Add(new SellerUnifiedInboxItemDto(
                "CustomDesign", r.Id, r.CustomerId, names.GetValueOrDefault(r.CustomerId, "Customer"),
                r.Title, r.Status.ToString(),
                r.LastBody is not null && r.LastBody.Length > 120 ? r.LastBody[..120] : r.LastBody,
                r.LastSentAtUtc ?? r.UpdatedAtUtc, r.UnreadCount));
        }

        return items.OrderByDescending(x => x.LastMessageAtUtc).ToList();
    }

    // --- Custom Design Production Guard & Post-Deposit Amendments (C46-C51 / G17-G18) ---
    public async Task<CustomRequestDetailDto> StartCustomProductionAsync(Guid customRequestId, string sellerId, CancellationToken ct)
    {
        var req = await _db.CustomDesignRequests
            .Include(r => r.Quotes)
            .FirstOrDefaultAsync(r => r.Id == customRequestId, ct)
            ?? throw new KeyNotFoundException("Custom design request not found.");

        if (!req.ConvertedOrderId.HasValue)
        {
            throw new DomainException("CUSTOM_ORDER_REQUIRED", "Custom request must be converted to an order before starting production.", StatusCodes.Status409Conflict);
        }
        if (req.PausedForAmendment)
        {
            throw new DomainException("AMENDMENT_PENDING", "Cannot start production while a post-deposit amendment proposal is pending customer approval.", StatusCodes.Status409Conflict);
        }

        var order = await _db.Orders.Include(o => o.Obligations).FirstOrDefaultAsync(o => o.Id == req.ConvertedOrderId.Value, ct)
            ?? throw new KeyNotFoundException("Converted order not found.");

        var requiredDeposit = order.Obligations
            .Where(o => o.Type is ObligationType.FixedDeposit or ObligationType.MadeToOrderDeposit)
            .Sum(o => o.AmountVnd);
        if (requiredDeposit > 0 && order.PaidAmountVnd < requiredDeposit)
        {
            throw new DomainException("DEPOSIT_NOT_VERIFIED",
                $"Verified deposit of {requiredDeposit:N0} VND is required before starting custom production (paid: {order.PaidAmountVnd:N0} VND).",
                StatusCodes.Status409Conflict);
        }

        req.Status = CustomRequestStatus.InProduction;
        req.ProductionStartedAtUtc ??= DateTimeOffset.UtcNow;
        req.UpdatedAtUtc = DateTimeOffset.UtcNow;
        order.Status = OrderStatus.InProgress;
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        return await LoadCustomDetailAsync(req.Id, ct);
    }

    public async Task<CustomAmendmentDto> ProposeCustomAmendmentAsync(Guid customRequestId, string sellerId, ProposeCustomAmendmentRequest input, CancellationToken ct)
    {
        var req = await _db.CustomDesignRequests.FirstOrDefaultAsync(r => r.Id == customRequestId, ct)
            ?? throw new KeyNotFoundException("Custom design request not found.");

        if (!req.ConvertedOrderId.HasValue)
        {
            throw new DomainException("NOT_CONVERTED_TO_ORDER", "Post-deposit amendments apply after the custom request has been converted to an order.");
        }
        var existingAmendments = await _db.CustomChangeProposals.Where(a => a.CustomRequestId == req.Id).ToListAsync(ct);
        if (existingAmendments.Any(a => a.Status == AmendmentProposalStatus.PendingCustomerApproval))
        {
            throw new DomainException("AMENDMENT_ALREADY_PENDING", "An amendment proposal is already pending customer approval.", StatusCodes.Status409Conflict);
        }

        var proposal = new CustomChangeProposal
        {
            CustomRequestId = req.Id,
            VersionNumber = existingAmendments.Count + 1,
            Summary = input.Summary.Trim(),
            PriceDeltaVnd = input.PriceDeltaVnd,
            DepositDeltaVnd = input.DepositDeltaVnd,
            NewLeadTimeDays = input.NewLeadTimeDays,
            NewTargetDeadline = input.NewTargetDeadline,
            Status = AmendmentProposalStatus.PendingCustomerApproval,
            ProposedBySellerId = sellerId
        };
        _db.CustomChangeProposals.Add(proposal);
        // Conservative default: pause affected work while awaiting customer confirmation
        req.PausedForAmendment = true;
        req.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToAccountAsync(_db, req.CustomerId, AppRoles.Customer, "N16", proposal.Id.ToString(),
            "CustomChangeProposal", proposal.Id.ToString(), $"/account/custom-requests/{req.Id}?amendment={proposal.Id}",
            "Đề xuất thay đổi thiết kế", "Custom design amendment proposed", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);

        return ToAmendmentDto(proposal);
    }

    public async Task<CustomAmendmentDto> RespondCustomAmendmentAsync(Guid customRequestId, Guid amendmentId, string customerId, RespondCustomAmendmentRequest input, CancellationToken ct)
    {
        var req = await _db.CustomDesignRequests.FirstOrDefaultAsync(r => r.Id == customRequestId, ct)
            ?? throw new KeyNotFoundException("Custom design request not found.");

        if (req.CustomerId != customerId)
            throw new UnauthorizedAccessException("Cannot respond to another customer's custom design amendment.");

        var proposal = await _db.CustomChangeProposals.FirstOrDefaultAsync(a => a.Id == amendmentId && a.CustomRequestId == req.Id, ct)
            ?? throw new KeyNotFoundException("Amendment proposal not found.");

        if (proposal.Status != AmendmentProposalStatus.PendingCustomerApproval)
            throw new DomainException("AMENDMENT_ALREADY_FINALIZED", "This amendment proposal has already been finalized.");

        proposal.CustomerNotes = input.CustomerNotes?.Trim();
        proposal.RespondedAtUtc = DateTimeOffset.UtcNow;
        req.PausedForAmendment = false;
        req.UpdatedAtUtc = DateTimeOffset.UtcNow;

        if (!input.Accept)
        {
            proposal.Status = AmendmentProposalStatus.Rejected;
            await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N17", $"{proposal.Id}:rejected",
                "CustomChangeProposal", proposal.Id.ToString(), $"/seller/custom-requests/{req.Id}?amendment={proposal.Id}",
                "Khách hàng từ chối thay đổi", "Customer declined amendment", CommerceNotifications.EmailMode.None, ct);
            await _db.SaveChangesAsync(ct);
            return ToAmendmentDto(proposal);
        }

        proposal.Status = AmendmentProposalStatus.Accepted;

        if (req.ConvertedOrderId.HasValue && proposal.PriceDeltaVnd != 0)
        {
            var order = await _db.Orders.Include(o => o.Obligations)
                .FirstOrDefaultAsync(o => o.Id == req.ConvertedOrderId.Value, ct);
            if (order is not null)
            {
                order.TotalAmountVnd = Math.Max(0, order.TotalAmountVnd + proposal.PriceDeltaVnd);
                order.UpdatedAtUtc = DateTimeOffset.UtcNow;

                if (proposal.PriceDeltaVnd > 0)
                {
                    _db.PaymentObligations.Add(new PaymentObligation
                    {
                        OrderId = order.Id,
                        Type = ObligationType.FixedBalance,
                        AmountVnd = proposal.PriceDeltaVnd,
                        PaymentReference = $"DEC-AMD-{order.OrderNumber[^6..]}-V{proposal.VersionNumber}",
                        Status = ObligationStatus.Pending,
                        ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(3)
                    });
                }
                else
                {
                    // Downward delta: reduce unpaid obligations first, then create pending RefundRecord for any overpayment (O-S04)
                    var reduction = Math.Abs(proposal.PriceDeltaVnd);
                    foreach (var ob in order.Obligations.Where(o => o.Status is ObligationStatus.Pending or ObligationStatus.PartiallyPaid).OrderByDescending(o => o.CreatedAtUtc))
                    {
                        if (reduction <= 0) break;
                        var unpaid = Math.Max(0, ob.AmountVnd - ob.PaidAmountVnd);
                        var cut = Math.Min(unpaid, reduction);
                        ob.AmountVnd -= cut;
                        reduction -= cut;
                        if (ob.AmountVnd <= ob.PaidAmountVnd) ob.Status = ObligationStatus.Paid;
                    }

                    if (reduction > 0 && order.PaidAmountVnd > order.TotalAmountVnd)
                    {
                        var refundAmount = Math.Min(reduction, order.PaidAmountVnd - order.TotalAmountVnd);
                        if (refundAmount > 0)
                        {
                            _db.RefundRecords.Add(new RefundRecord
                            {
                                OrderId = order.Id,
                                IdempotencyKey = $"amendment-refund:{proposal.Id:N}",
                                AmountVnd = refundAmount,
                                Status = RefundStatus.PendingApproval,
                                ExecutionMode = "ManualBankTransfer"
                            });
                        }
                    }
                }
            }
        }

        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N17", $"{proposal.Id}:accepted",
            "CustomChangeProposal", proposal.Id.ToString(), $"/seller/custom-requests/{req.Id}?amendment={proposal.Id}",
            "Khách hàng chấp nhận thay đổi", "Customer accepted amendment", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        return ToAmendmentDto(proposal);
    }

    public async Task<IReadOnlyList<CustomAmendmentDto>> ListCustomAmendmentsAsync(Guid customRequestId, string userId, string role, CancellationToken ct)
    {
        var req = await _db.CustomDesignRequests.FirstOrDefaultAsync(r => r.Id == customRequestId, ct)
            ?? throw new KeyNotFoundException("Custom design request not found.");
        if (role != AppRoles.Seller && !(role == AppRoles.Customer && req.CustomerId == userId))
            throw new UnauthorizedAccessException("Not authorized to view amendments for this custom request.");
        var rows = await _db.CustomChangeProposals.Where(a => a.CustomRequestId == req.Id).OrderBy(a => a.VersionNumber).ToListAsync(ct);
        return rows.Select(ToAmendmentDto).ToList();
    }

    private Task AcquireThreadLockAsync(Guid conversationId, CancellationToken ct)
    {
        var key = BitConverter.ToInt64(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"support-thread:{conversationId}")), 0);
        return _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key});", ct);
    }

    private async Task<SupportConversation> LoadAuthorizedConversationAsync(Guid conversationId, string userId, string role, CancellationToken ct)
    {
        if (role == AppRoles.Owner)
        {
            throw new UnauthorizedAccessException("Owner accounts are strictly isolated from private Customer-Seller support chat (ADR-08).");
        }
        var conv = await _db.SupportConversations.FirstOrDefaultAsync(c => c.Id == conversationId, ct)
            ?? throw new KeyNotFoundException("Support conversation not found.");
        if (role == AppRoles.Seller || (role == AppRoles.Customer && conv.CustomerId == userId))
        {
            return conv;
        }
        throw new UnauthorizedAccessException("You are not authorized to access this support conversation.");
    }

    private async Task<CustomRequestDetailDto> LoadCustomDetailAsync(Guid id, CancellationToken ct)
    {
        var r = await _db.CustomDesignRequests
            .Include(x => x.Messages).Include(x => x.Revisions).Include(x => x.Quotes)
            .Include(x => x.Proofs).Include(x => x.CommercializationConsent)
            .FirstAsync(x => x.Id == id, ct);

        return new CustomRequestDetailDto(r.Id, r.CustomerId, r.Title, r.BriefDescription, r.TargetBudgetVnd, r.DesiredDate,
            r.Status, r.ConvertedOrderId,
            r.CommercializationConsent?.SellerRequested ?? false,
            r.CommercializationConsent?.CustomerGranted,
            r.CreatedAtUtc,
            r.Messages.OrderBy(m => m.SentAtUtc).Select(m => new CustomDesignMessageDto(m.Id, m.SenderUserId, m.SenderRole, m.Body, m.AttachmentMediaId, m.SentAtUtc)).ToList(),
            r.Revisions.OrderBy(v => v.VersionNumber).Select(v => new CustomDesignRevisionDto(v.Id, v.VersionNumber, v.Summary, v.PreviewMediaId, v.IsApprovedByCustomer, v.ApprovedAtUtc)).ToList(),
            r.Quotes.OrderBy(q => q.VersionNumber).Select(q => new CustomQuoteDto(q.Id, q.VersionNumber, q.ItemPriceVnd, q.EstimatedShippingVnd, q.DepositRequiredVnd, q.EstimatedLeadTimeDays, q.ExpiresAtUtc, q.IsAcceptedByCustomer, q.AcceptedAtUtc)).ToList(),
            r.Proofs.OrderBy(p => p.VersionNumber).Select(p => new FinishedProofDto(p.Id, p.VersionNumber, p.Notes, p.ProofMediaId, p.IsApprovedByCustomer, p.ApprovedAtUtc)).ToList());
    }

    private static SupportMessageDto ToMessageDto(SupportMessage m)
    {
        var ids = string.IsNullOrWhiteSpace(m.AttachmentMediaIdsJson)
            ? new List<Guid>()
            : JsonSerializer.Deserialize<List<Guid>>(m.AttachmentMediaIdsJson) ?? new List<Guid>();
        return new SupportMessageDto(m.Id, m.ConversationId, m.SenderUserId, m.SenderRole, m.Body, ids,
            m.ClientMessageId, m.RelatedOrderId, m.RelatedCustomRequestId, m.RelatedAfterSalesCaseId, m.IsFromAiEscalation, m.SentAtUtc);
    }

    private static CustomAmendmentDto ToAmendmentDto(CustomChangeProposal p) =>
        new(p.Id, p.CustomRequestId, p.VersionNumber, p.Summary, p.PriceDeltaVnd, p.DepositDeltaVnd,
            p.NewLeadTimeDays, p.NewTargetDeadline, p.Status, p.ProposedBySellerId, p.CustomerNotes, p.RespondedAtUtc, p.CreatedAtUtc);
}
