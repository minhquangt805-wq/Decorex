using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Hubs;
using Decorex.Api.Shared.Adapters;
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
    private readonly CheckoutPaymentShippingService _checkout;
    private readonly IPaymentProvider _payment;

    public SupportChatService(AppDbContext db, IHubContext<CommerceHub> hub, CheckoutPaymentShippingService checkout, IPaymentProvider payment)
    {
        _db = db;
        _hub = hub;
        _checkout = checkout;
        _payment = payment;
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

    public Task<SupportMessageDto> SendMessageAsync(Guid conversationId, string userId, string role, SendSupportMessageRequest req, CancellationToken ct) =>
        SendMessageCoreAsync(conversationId, userId, role, req, false, ct);

    private async Task<SupportMessageDto> SendMessageCoreAsync(
        Guid conversationId, string userId, string role, SendSupportMessageRequest req, bool fromAiEscalation, CancellationToken ct)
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
                if (existing.SenderUserId != userId || existing.IsFromAiEscalation != fromAiEscalation || existing.Body != req.Body.Trim() || !ToMessageDto(existing).AttachmentMediaIds.OrderBy(x => x).SequenceEqual(expected) ||
                    existing.RelatedOrderId != req.RelatedOrderId || existing.RelatedCustomRequestId != req.RelatedCustomRequestId || existing.RelatedAfterSalesCaseId != req.RelatedAfterSalesCaseId)
                    throw new DomainException("CLIENT_MESSAGE_ID_CONFLICT", "Message ID already identifies a different committed message.", StatusCodes.Status409Conflict);
                return ToMessageDto(existing);
            }
        }

        if ((req.RelatedOrderId.HasValue && !await _db.Orders.AnyAsync(o => o.Id == req.RelatedOrderId && o.CustomerId == conv.CustomerId, ct)) ||
            (req.RelatedCustomRequestId.HasValue && !await _db.CustomDesignRequests.AnyAsync(r => r.Id == req.RelatedCustomRequestId && r.CustomerId == conv.CustomerId, ct)) ||
            (req.RelatedAfterSalesCaseId.HasValue && !await (from c in _db.AfterSalesCases join o in _db.Orders on c.OrderId equals o.Id where c.Id == req.RelatedAfterSalesCaseId && o.CustomerId == conv.CustomerId select c.Id).AnyAsync(ct)))
            throw new DomainException("INVALID_SUPPORT_RESOURCE", "Linked support resources must belong to this conversation customer.", StatusCodes.Status403Forbidden);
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
            IsFromAiEscalation = fromAiEscalation,
            SentAtUtc = now
        };
        _db.SupportMessages.Add(msg);
        conv.LastMessageAtUtc = now;
        conv.UpdatedAtUtc = now;
        conv.Status = SupportThreadStatus.Open;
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

        var body = string.IsNullOrWhiteSpace(req.CustomerNote)
            ? $"[AI Escalation Summary]\n{req.SelectedTranscriptSummary.Trim()}"
            : $"[AI Escalation Summary]\n{req.SelectedTranscriptSummary.Trim()}\n\n[Customer Note]\n{req.CustomerNote.Trim()}";
        if (body.Length > 4000) throw new DomainException("MESSAGE_TOO_LONG", "The selected summary and note must fit within 4000 characters.");
        var convDto = await GetOrCreateMySupportConversationAsync(customerId, ct);
        return await SendMessageCoreAsync(convDto.Id, customerId, AppRoles.Customer,
            new SendSupportMessageRequest(body, req.SelectedAttachmentMediaIds, req.ClientMessageId, req.RelatedOrderId, req.RelatedCustomRequestId, req.RelatedAfterSalesCaseId), true, ct);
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
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var req = await _db.CustomDesignRequests.Include(r => r.Quotes).Include(r => r.Revisions)
            .SingleOrDefaultAsync(r => r.Id == customRequestId, ct) ?? throw new KeyNotFoundException("Custom design request not found.");
        if (!req.ConvertedOrderId.HasValue)
            throw new DomainException("CUSTOM_ORDER_REQUIRED", "Custom request must be converted to an order before starting production.", StatusCodes.Status409Conflict);
        await _checkout.AcquireOrderLockAsync(req.ConvertedOrderId.Value, ct);
        var order = await _db.Orders.Include(o => o.Obligations).Include(o => o.Items).Include(o => o.Shipments)
            .SingleAsync(o => o.Id == req.ConvertedOrderId.Value, ct);
        if (req.Status is not (CustomRequestStatus.ConvertedToOrder or CustomRequestStatus.InProduction) ||
            order.Status is not (OrderStatus.PendingPayment or OrderStatus.Confirmed or OrderStatus.InProgress or OrderStatus.PartiallyShipped) ||
            !HasUnhandedCustomParcel(order))
            throw new DomainException("INVALID_PRODUCTION_STATE", "Cannot start production on a cancelled, dispatched, proof-approved or closed agreement.", StatusCodes.Status409Conflict);
        if (req.PausedForAmendment)
            throw new DomainException("AMENDMENT_PENDING", "Cannot start production while a post-deposit amendment proposal is pending customer approval.", StatusCodes.Status409Conflict);
        await EnsureProductionAgreementAndDepositAsync(req, order, ct);
        if (await _db.AfterSalesCases.AnyAsync(c => c.OrderId == order.Id &&
            (c.Type == AfterSalesType.Cancellation || c.Type == AfterSalesType.DeadlineDelay || c.Type == AfterSalesType.DeliveryDispute) &&
            (c.Status == AfterSalesStatus.Open || c.Status == AfterSalesStatus.UnderReview || c.Status == AfterSalesStatus.InspectionPending || c.Status == AfterSalesStatus.Approved), ct))
            throw new DomainException("ORDER_CASE_PENDING", "Resolve the blocking order case before starting production.", StatusCodes.Status409Conflict);
        if (req.Status == CustomRequestStatus.InProduction && req.ProductionStartedAtUtc.HasValue &&
            order.Status is OrderStatus.InProgress or OrderStatus.PartiallyShipped)
        {
            await tx.CommitAsync(ct);
            return await LoadCustomDetailAsync(req.Id, ct);
        }
        if (order.Status is not (OrderStatus.Confirmed or OrderStatus.PartiallyShipped))
            throw new DomainException("ORDER_NOT_CONFIRMED", "The agreement must have its committed payment verified before production.", StatusCodes.Status409Conflict);
        req.Status = CustomRequestStatus.InProduction;
        req.ProductionStartedAtUtc ??= DateTimeOffset.UtcNow;
        req.UpdatedAtUtc = DateTimeOffset.UtcNow;
        if (order.Status != OrderStatus.PartiallyShipped)
            order.Status = OrderStatus.InProgress;
        order.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await LoadCustomDetailAsync(req.Id, ct);
    }

    private async Task<CustomQuote> EnsureProductionAgreementAndDepositAsync(CustomDesignRequest req, Order order, CancellationToken ct)
    {
        var quote = req.Quotes.OrderByDescending(q => q.VersionNumber).FirstOrDefault();
        var revision = req.Revisions.OrderByDescending(r => r.VersionNumber).FirstOrDefault();
        var line = order.Items.SingleOrDefault(i => i.IsCustom && i.CustomRequestId == req.Id);
        if (order.CustomerId != req.CustomerId || !order.HasCustomItems || line is null || quote is null || revision is null ||
            !quote.IsAcceptedByCustomer || !quote.AcceptedAtUtc.HasValue || quote.ChangesRequestedAtUtc.HasValue ||
            !revision.IsApprovedByCustomer || revision.ChangesRequestedAtUtc.HasValue || quote.ApprovedDesignRevisionId != revision.Id)
            throw new DomainException("CUSTOM_AGREEMENT_REQUIRED", "An exact accepted quote and its approved design must belong to the converted order.", StatusCodes.Status409Conflict);
        var deposits = order.Obligations.Where(o => !o.IsEstimateOnly &&
            (o.Type == ObligationType.FixedDeposit || o.Type == ObligationType.MadeToOrderDeposit)).ToList();
        var required = Math.Min(quote.DepositRequiredVnd, line.NetLineTotalVnd);
        if (deposits.Sum(o => o.AmountVnd) < required || deposits.Any(o => o.Status != ObligationStatus.Paid || o.PaidAmountVnd < o.AmountVnd))
            throw new DomainException("DEPOSIT_NOT_VERIFIED", "The exact required deposit obligations must be fully verified before production.", StatusCodes.Status409Conflict);
        if (deposits.Count > 0)
        {
            var ids = deposits.Select(o => o.Id).ToArray();
            var allocations = await (from a in _db.PaymentAllocations
                join p in _db.PaymentTransactions on a.PaymentTransactionId equals p.Id
                where ids.Contains(a.PaymentObligationId) && p.OrderId == order.Id && p.Status == PaymentTransactionStatus.Verified
                select a).ToListAsync(ct);
            if (deposits.Any(o => allocations.Where(a => a.PaymentObligationId == o.Id).Sum(a => a.AllocatedAmountVnd) < o.AmountVnd))
                throw new DomainException("DEPOSIT_NOT_VERIFIED", "Verified receipt allocations do not satisfy the deposit obligations.", StatusCodes.Status409Conflict);
        }
        return quote;
    }

    public async Task<CustomAmendmentDto> ProposeCustomAmendmentAsync(Guid customRequestId, string sellerId, ProposeCustomAmendmentRequest input, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var req = await _db.CustomDesignRequests.Include(r => r.Quotes).Include(r => r.Revisions)
            .SingleOrDefaultAsync(r => r.Id == customRequestId, ct) ?? throw new KeyNotFoundException("Custom design request not found.");
        var order = await LoadAmendableOrderAsync(req, ct);
        var quote = await EnsureProductionAgreementAndDepositAsync(req, order, ct);
        var existing = await _db.CustomChangeProposals.Where(a => a.CustomRequestId == req.Id).ToListAsync(ct);
        if (existing.Any(a => a.Status == AmendmentProposalStatus.PendingCustomerApproval))
            throw new DomainException("AMENDMENT_ALREADY_PENDING", "An amendment proposal is already pending customer approval.", StatusCodes.Status409Conflict);
        ValidateAmendmentMoney(order, quote, existing, input.PriceDeltaVnd, input.DepositDeltaVnd);
        DateOnly? target = input.NewTargetDeadline;
        if (input.NewLeadTimeDays.HasValue)
        {
            // The original agreement clock is immutable and may never be reconstructed from a seller start click.
            if (!req.CommitmentSatisfiedAtUtc.HasValue)
                throw new DomainException("COMMITMENT_CLOCK_UNKNOWN", "Legacy commitment requires verified evidence before recalculating its deadline.", StatusCodes.Status409Conflict);
            var calculated = DateOnly.FromDateTime(req.CommitmentSatisfiedAtUtc.Value.ToOffset(TimeSpan.FromHours(7)).DateTime).AddDays(input.NewLeadTimeDays.Value);
            if (target.HasValue && target != calculated)
                throw new DomainException("AMENDMENT_DEADLINE_CONFLICT", "Lead time and target deadline must describe the same agreed date.", StatusCodes.Status409Conflict);
            target = calculated;
        }
        var proposal = new CustomChangeProposal
        {
            CustomRequestId = req.Id,
            VersionNumber = existing.Count + 1,
            Summary = input.Summary.Trim(),
            PriceDeltaVnd = input.PriceDeltaVnd,
            DepositDeltaVnd = input.DepositDeltaVnd,
            NewLeadTimeDays = input.NewLeadTimeDays,
            NewTargetDeadline = target,
            Status = AmendmentProposalStatus.PendingCustomerApproval,
            ProposedBySellerId = sellerId
        };
        _db.CustomChangeProposals.Add(proposal);
        req.PausedForAmendment = true;
        req.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToAccountAsync(_db, req.CustomerId, AppRoles.Customer, "N16", proposal.Id.ToString(),
            "CustomChangeProposal", proposal.Id.ToString(), $"/account/custom-requests/{req.Id}?amendment={proposal.Id}",
            "Đề xuất thay đổi thiết kế", "Custom design amendment proposed", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToAmendmentDto(proposal);
    }

    public async Task<CustomAmendmentDto> RespondCustomAmendmentAsync(Guid customRequestId, Guid amendmentId, string customerId, RespondCustomAmendmentRequest input, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var req = await _db.CustomDesignRequests.Include(r => r.Quotes).Include(r => r.Revisions)
            .SingleOrDefaultAsync(r => r.Id == customRequestId, ct) ?? throw new KeyNotFoundException("Custom design request not found.");
        if (req.CustomerId != customerId) throw new UnauthorizedAccessException("Cannot respond to another customer's custom design amendment.");
        var order = await LoadAmendableOrderAsync(req, ct);
        var quote = await EnsureProductionAgreementAndDepositAsync(req, order, ct);
        var proposal = await _db.CustomChangeProposals.SingleOrDefaultAsync(a => a.Id == amendmentId && a.CustomRequestId == req.Id, ct)
            ?? throw new KeyNotFoundException("Amendment proposal not found.");
        if (proposal.Status != AmendmentProposalStatus.PendingCustomerApproval)
            throw new DomainException("AMENDMENT_ALREADY_FINALIZED", "This amendment proposal has already been finalized.", StatusCodes.Status409Conflict);
        var existing = await _db.CustomChangeProposals.Where(a => a.CustomRequestId == req.Id).ToListAsync(ct);
        if (input.Accept)
        {
            ValidateAmendmentMoney(order, quote, existing, proposal.PriceDeltaVnd, proposal.DepositDeltaVnd);
            // Preserve original agreed line and quote, but update the aggregate qualifying merchandise total.
            order.SubtotalVnd = checked(order.SubtotalVnd + proposal.PriceDeltaVnd);
            order.TotalAmountVnd = checked(order.TotalAmountVnd + proposal.PriceDeltaVnd);
            order.UpdatedAtUtc = DateTimeOffset.UtcNow;
            if (proposal.PriceDeltaVnd > 0)
            {
                foreach (var (kind, amount, suffix) in new[] {
                    (ObligationType.MadeToOrderDeposit, proposal.DepositDeltaVnd, "DEP"),
                    (ObligationType.FixedBalance, proposal.PriceDeltaVnd - proposal.DepositDeltaVnd, "BAL") })
                {
                    if (amount <= 0) continue;
                    var reference = $"DEC-AMD-{proposal.Id:N}-{suffix}";
                    var qr = await _payment.CreateQrIntentAsync(reference, amount, ct);
                    _db.PaymentObligations.Add(new PaymentObligation { OrderId = order.Id, Type = kind,
                        AmountVnd = amount, PaymentReference = reference, QrCodePayload = qr.QrCodePayload,
                        Status = ObligationStatus.Pending, ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(3) });
                }
            }
            else if (proposal.PriceDeltaVnd < 0)
            {
                var reduction = -proposal.PriceDeltaVnd;
                // Only this custom request's earlier accepted amendment balance charges are adjustable here.
                foreach (var ob in order.Obligations.Where(o => o.Type == ObligationType.FixedBalance &&
                    o.PaymentReference.StartsWith("DEC-AMD-", StringComparison.Ordinal) &&
                    (o.Status == ObligationStatus.Pending || o.Status == ObligationStatus.PartiallyPaid)).OrderByDescending(o => o.CreatedAtUtc))
                {
                    if (reduction == 0) break;
                    var cut = Math.Min(Math.Max(0, ob.AmountVnd - ob.PaidAmountVnd), reduction);
                    ob.AmountVnd -= cut;
                    reduction -= cut;
                    if (cut > 0)
                    {
                        ob.Status = ob.AmountVnd == ob.PaidAmountVnd ? ObligationStatus.Cancelled : ob.Status;
                        ob.QrCodePayload = ob.Status == ObligationStatus.Cancelled ? null :
                            (await _payment.CreateQrIntentAsync(ob.PaymentReference, ob.AmountVnd - ob.PaidAmountVnd, ct)).QrCodePayload;
                    }
                }
                var priorRefunds = await _db.RefundRecords.Where(r => r.OrderId == order.Id && r.Status != RefundStatus.Rejected)
                    .SumAsync(r => (long?)r.AmountVnd, ct) ?? 0;
                var refund = Math.Min(reduction, Math.Max(0, order.PaidAmountVnd - priorRefunds - order.TotalAmountVnd));
                if (refund > 0)
                    _db.RefundRecords.Add(new RefundRecord { OrderId = order.Id, IdempotencyKey = $"amendment-refund:{proposal.Id:N}",
                        AmountVnd = refund, Status = RefundStatus.PendingApproval, ExecutionMode = "Manual" });
            }
            if (proposal.NewTargetDeadline.HasValue)
            {
                if (!req.CommitmentSatisfiedAtUtc.HasValue)
                    throw new DomainException("COMMITMENT_CLOCK_UNKNOWN", "Legacy commitment requires verified evidence before changing its deadline.", StatusCodes.Status409Conflict);
                req.CommittedDeadlineUtc = CustomCommitmentDeadline.EndOfVietnamDayUtc(proposal.NewTargetDeadline.Value);
            }
            // A changed agreement requires fresh proof, not dispatch using a previously approved photo.
            if (req.Status is CustomRequestStatus.ProofSubmitted or CustomRequestStatus.ProofApproved)
                req.Status = CustomRequestStatus.InProduction;
            proposal.Status = AmendmentProposalStatus.Accepted;
        }
        else proposal.Status = AmendmentProposalStatus.Rejected;
        proposal.CustomerNotes = input.CustomerNotes?.Trim();
        proposal.RespondedAtUtc = DateTimeOffset.UtcNow;
        req.PausedForAmendment = false;
        req.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await CommerceNotifications.ToRoleAsync(_db, AppRoles.Seller, "N17", $"{proposal.Id}:{(input.Accept ? "accepted" : "rejected")}",
            "CustomChangeProposal", proposal.Id.ToString(), $"/seller/custom-requests/{req.Id}?amendment={proposal.Id}",
            input.Accept ? "Khách hàng chấp nhận thay đổi" : "Khách hàng từ chối thay đổi",
            input.Accept ? "Customer accepted amendment" : "Customer declined amendment", CommerceNotifications.EmailMode.None, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return ToAmendmentDto(proposal);
    }

    private async Task<Order> LoadAmendableOrderAsync(CustomDesignRequest req, CancellationToken ct)
    {
        if (!req.ConvertedOrderId.HasValue)
            throw new DomainException("NOT_CONVERTED_TO_ORDER", "Post-deposit amendments apply after the custom request has been converted to an order.", StatusCodes.Status409Conflict);
        await _checkout.AcquireOrderLockAsync(req.ConvertedOrderId.Value, ct);
        var order = await _db.Orders.Include(o => o.Obligations).Include(o => o.Items).Include(o => o.Shipments)
            .SingleAsync(o => o.Id == req.ConvertedOrderId.Value, ct);
        if (req.Status is not (CustomRequestStatus.ConvertedToOrder or CustomRequestStatus.InProduction or CustomRequestStatus.ProofSubmitted or CustomRequestStatus.ProofApproved) ||
            order.Status is not (OrderStatus.Confirmed or OrderStatus.InProgress or OrderStatus.PartiallyShipped) ||
            !HasUnhandedCustomParcel(order))
            throw new DomainException("INVALID_AMENDMENT_STATE", "The agreement cannot be amended before verified commitment or after cancellation or dispatch.", StatusCodes.Status409Conflict);
        return order;
    }

    // A combined order has one canonical parcel; a split order's stocked wave can
    // already be in transit while the custom/made-to-order wave still awaits production.
    private static bool HasUnhandedCustomParcel(Order order)
    {
        var relevant = order.Shipments.Where(s => order.DeliveryMode != DeliveryMode.Split ||
            !s.ShipmentGroupLabel.Contains("Stocked", StringComparison.OrdinalIgnoreCase)).ToList();
        return relevant.Count == 1 && relevant[0].Status == ShipmentStatus.PendingDispatch &&
            relevant[0].DispatchIntentState == DispatchIntentState.None;
    }

    private static void ValidateAmendmentMoney(Order order, CustomQuote quote, List<CustomChangeProposal> existing, long priceDelta, long depositDelta)
    {
        var agreedGoods = quote.ItemPriceVnd + existing.Where(a => a.Status == AmendmentProposalStatus.Accepted).Sum(a => a.PriceDeltaVnd);
        if (agreedGoods + priceDelta < 0 || order.TotalAmountVnd + priceDelta < 0 || order.SubtotalVnd + priceDelta < 0)
            throw new DomainException("INVALID_AMENDMENT_AMOUNT", "An amendment cannot reduce agreed merchandise or liability below zero.", StatusCodes.Status409Conflict);
        if (depositDelta < 0 || depositDelta > Math.Max(0, priceDelta))
            throw new DomainException("AMENDMENT_DEPOSIT_ALLOCATION_REQUIRED", "A deposit decrease or independent deposit change requires an explicit settlement allocation; it cannot silently change received funds.", StatusCodes.Status409Conflict);
        if (priceDelta < 0 && (order.Shipments.Any(s => s.CodExpectedVnd > 0) ||
            order.Obligations.Any(o => !o.IsEstimateOnly && o.Status is ObligationStatus.Pending or ObligationStatus.PartiallyPaid &&
                !(o.Type == ObligationType.FixedBalance && o.PaymentReference.StartsWith("DEC-AMD-", StringComparison.Ordinal)))))
            throw new DomainException("AMENDMENT_ALLOCATION_REQUIRED", "A reduction affecting other unpaid or COD obligations requires an explicit agreed allocation.", StatusCodes.Status409Conflict);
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
            r.Proofs.OrderBy(p => p.VersionNumber).Select(p => new FinishedProofDto(p.Id, p.VersionNumber, p.Notes, p.ProofMediaId, p.IsApprovedByCustomer, p.ApprovedAtUtc)).ToList(),
            Quantity: r.Quantity, CommitmentSatisfiedAtUtc: r.CommitmentSatisfiedAtUtc, CommittedDeadlineUtc: r.CommittedDeadlineUtc);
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
