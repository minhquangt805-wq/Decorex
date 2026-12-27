using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Decorex.Api.Shared.Hubs;
using Decorex.Api.Shared.Security;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Services;

public sealed class EngagementAndSupportService
{
    private readonly AppDbContext _db;
    private readonly IAiProvider _ai;
    private readonly IHubContext<CommerceHub> _hub;

    public EngagementAndSupportService(AppDbContext db, IAiProvider ai, IHubContext<CommerceHub> hub)
    {
        _db = db;
        _ai = ai;
        _hub = hub;
    }

    // --- Verified Product Reviews ---
    public async Task<PagedResult<ProductReviewDto>> ListProductReviewsAsync(Guid productId, int page, int pageSize, CancellationToken ct)
    {
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var q = _db.ProductReviews.Where(r => r.ProductId == productId && !r.IsHidden);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(r => r.CreatedAtUtc).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);

        var customerIds = rows.Select(r => r.CustomerId).Distinct().ToList();
        var names = await _db.Users.Where(u => customerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        var items = rows.Select(r =>
        {
            var rawName = names.GetValueOrDefault(r.CustomerId, "Customer");
            var display = r.IsAnonymous ? MaskName(rawName) : rawName;
            return new ProductReviewDto(r.Id, r.ProductId, r.OrderId, display, r.IsAnonymous, r.Rating, r.Comment, r.SellerReply, r.SellerRepliedAtUtc, r.CreatedAtUtc);
        }).ToList();

        return PaginationHelper.Create(items, p, ps, total);
    }

    public async Task<ProductReviewDto> CreateVerifiedReviewAsync(string customerId, CreateReviewRequest req, CancellationToken ct)
    {
        var order = await _db.Orders.Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == req.OrderId && o.CustomerId == customerId, ct)
            ?? throw new KeyNotFoundException("Order not found.");

        if (order.Status != OrderStatus.Delivered && order.Status != OrderStatus.Completed)
        {
            throw new DomainException("REVIEW_NOT_ELIGIBLE", "Reviews can only be submitted after delivery/completion.");
        }

        var variantIds = await _db.ProductVariants.Where(v => v.ProductId == req.ProductId).Select(v => v.Id).ToListAsync(ct);
        if (!order.Items.Any(i => i.VariantId.HasValue && variantIds.Contains(i.VariantId.Value)))
        {
            throw new DomainException("PRODUCT_NOT_IN_ORDER", "This product was not purchased in the specified order.");
        }

        if (await _db.ProductReviews.AnyAsync(r => r.ProductId == req.ProductId && r.OrderId == req.OrderId && r.CustomerId == customerId, ct))
        {
            throw new DomainException("DUPLICATE_REVIEW", "You have already reviewed this product for this order.", StatusCodes.Status409Conflict);
        }

        var review = new ProductReview
        {
            ProductId = req.ProductId,
            OrderId = req.OrderId,
            CustomerId = customerId,
            Rating = req.Rating,
            Comment = req.Comment.Trim(),
            IsAnonymous = req.IsAnonymous,
            AllowPublicCustomPhoto = req.AllowPublicCustomPhoto
        };
        _db.ProductReviews.Add(review);
        await _db.SaveChangesAsync(ct);

        var user = await _db.Users.FindAsync(new object[] { customerId }, ct);
        var display = review.IsAnonymous ? MaskName(user?.FullName ?? "Customer") : (user?.FullName ?? "Customer");
        return new ProductReviewDto(review.Id, review.ProductId, review.OrderId, display, review.IsAnonymous, review.Rating, review.Comment, null, null, review.CreatedAtUtc);
    }

    public async Task<ProductReviewDto> ReplyToReviewAsync(Guid reviewId, SellerReplyReviewRequest req, CancellationToken ct)
    {
        var r = await _db.ProductReviews.FindAsync(new object[] { reviewId }, ct) ?? throw new KeyNotFoundException("Review not found.");
        r.SellerReply = req.Reply.Trim();
        r.SellerRepliedAtUtc = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        var user = await _db.Users.FindAsync(new object[] { r.CustomerId }, ct);
        var display = r.IsAnonymous ? MaskName(user?.FullName ?? "Customer") : (user?.FullName ?? "Customer");
        return new ProductReviewDto(r.Id, r.ProductId, r.OrderId, display, r.IsAnonymous, r.Rating, r.Comment, r.SellerReply, r.SellerRepliedAtUtc, r.CreatedAtUtc);
    }

    public async Task ReportReviewAsync(Guid reviewId, string userId, ReportReviewRequest req, CancellationToken ct)
    {
        if (!await _db.ProductReviews.AnyAsync(r => r.Id == reviewId, ct)) throw new KeyNotFoundException("Review not found.");
        _db.ReviewReports.Add(new ReviewReport { ReviewId = reviewId, ReportedByUserId = userId, Reason = req.Reason.Trim() });
        await _db.SaveChangesAsync(ct);
    }

    // --- Membership, Vouchers & Leaderboard ---
    public async Task<IReadOnlyList<VoucherDto>> ListActiveVouchersAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return await _db.Vouchers
            .Where(v => v.IsActive && v.ExpiresAtUtc > now)
            .OrderBy(v => v.MinOrderSubtotalVnd)
            .Select(v => new VoucherDto(v.Id, v.Code, v.TitleVi, v.TitleEn, v.DiscountType, v.DiscountValue, v.MaxDiscountVnd, v.MinOrderSubtotalVnd, v.UsageLimit, v.UsedCount, v.RequiredTierCode, v.IsActive, v.ExpiresAtUtc))
            .ToListAsync(ct);
    }

    public async Task<VoucherDto> CreateVoucherAsync(string sellerId, CreateVoucherRequest req, CancellationToken ct)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        if (await _db.Vouchers.AnyAsync(v => v.Code == code, ct))
        {
            throw new DomainException("DUPLICATE_VOUCHER", "Voucher code already exists.", StatusCodes.Status409Conflict);
        }

        var v = new Voucher
        {
            Code = code,
            TitleVi = req.TitleVi.Trim(),
            TitleEn = req.TitleEn.Trim(),
            DiscountType = req.DiscountType,
            DiscountValue = req.DiscountValue,
            MaxDiscountVnd = req.MaxDiscountVnd,
            MinOrderSubtotalVnd = req.MinOrderSubtotalVnd,
            UsageLimit = req.UsageLimit,
            RequiredTierCode = req.RequiredTierCode,
            StartsAtUtc = req.StartsAtUtc,
            ExpiresAtUtc = req.ExpiresAtUtc,
            IsActive = true
        };
        _db.Vouchers.Add(v);
        await _db.SaveChangesAsync(ct);
        return new VoucherDto(v.Id, v.Code, v.TitleVi, v.TitleEn, v.DiscountType, v.DiscountValue, v.MaxDiscountVnd, v.MinOrderSubtotalVnd, v.UsageLimit, v.UsedCount, v.RequiredTierCode, v.IsActive, v.ExpiresAtUtc);
    }

    public async Task<MembershipSummaryDto> GetCustomerMembershipAsync(string customerId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var ym = now.ToString("yyyy-MM");
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);

        var qualifying = await _db.Orders
            .Where(o => o.CustomerId == customerId && o.CreatedAtUtc >= monthStart && o.Status != OrderStatus.Cancelled)
            .SumAsync(o => (long?)(o.PaidAmountVnd - o.RefundedAmountVnd), ct) ?? 0;

        var rules = await _db.MembershipTierRules.OrderBy(r => r.MinMonthlySpendVnd).ToListAsync(ct);
        var current = rules.LastOrDefault(r => qualifying >= r.MinMonthlySpendVnd) ?? new MembershipTierRule { Code = "BRONZE", MinMonthlySpendVnd = 0 };
        var next = rules.FirstOrDefault(r => r.MinMonthlySpendVnd > current.MinMonthlySpendVnd);

        return new MembershipSummaryDto(
            customerId, ym, qualifying, current.Code,
            next?.Code ?? current.Code,
            next is null ? 0 : Math.Max(0, next.MinMonthlySpendVnd - qualifying));
    }

    public async Task<IReadOnlyList<LeaderboardEntryDto>> GetLeaderboardAsync(CancellationToken ct)
    {
        var monthStart = new DateTimeOffset(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var totals = await _db.Orders
            .Where(o => o.CreatedAtUtc >= monthStart && o.Status != OrderStatus.Cancelled && o.PaidAmountVnd > 0)
            .GroupBy(o => o.CustomerId)
            .Select(g => new { CustomerId = g.Key, Spend = g.Sum(x => x.PaidAmountVnd - x.RefundedAmountVnd) })
            .OrderByDescending(x => x.Spend)
            .Take(10)
            .ToListAsync(ct);

        var ids = totals.Select(t => t.CustomerId).ToList();
        var users = await _db.Users.Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var rules = await _db.MembershipTierRules.OrderBy(r => r.MinMonthlySpendVnd).ToListAsync(ct);

        return totals.Select((t, idx) =>
        {
            var tier = rules.LastOrDefault(r => t.Spend >= r.MinMonthlySpendVnd)?.Code ?? "BRONZE";
            return new LeaderboardEntryDto(idx + 1, MaskName(users.GetValueOrDefault(t.CustomerId, "Customer")), t.Spend, tier);
        }).ToList();
    }

    // --- Notifications ---
    public async Task<IReadOnlyList<NotificationDto>> ListNotificationsAsync(string userId, CancellationToken ct) =>
        await _db.Notifications
            .Where(n => n.RecipientUserId == userId)
            .OrderByDescending(n => n.CreatedAtUtc)
            .Take(50)
            .Select(n => new NotificationDto(n.Id, n.Category, n.TitleVi, n.TitleEn, n.BodyVi, n.BodyEn, n.ActionUrl, n.IsRead, n.CreatedAtUtc))
            .ToListAsync(ct);

    public async Task MarkNotificationReadAsync(string userId, Guid notificationId, CancellationToken ct)
    {
        var n = await _db.Notifications.FirstOrDefaultAsync(x => x.Id == notificationId && x.RecipientUserId == userId, ct)
            ?? throw new KeyNotFoundException("Notification not found.");
        n.IsRead = true;
        await _db.SaveChangesAsync(ct);
    }

    // --- CMS & Policies (AuthorityScope enforced per ADR-08 / A07) ---
    public async Task<IReadOnlyList<CmsBlockDto>> ListCmsBlocksAsync(bool includeDrafts, CancellationToken ct)
    {
        var q = _db.CmsBlocks.AsQueryable();
        if (!includeDrafts) q = q.Where(b => b.IsPublished);
        return await q.OrderBy(b => b.Key)
            .Select(b => new CmsBlockDto(b.Key, b.TitleVi, b.TitleEn, b.BodyVi, b.BodyEn, b.IsPublished, b.UpdatedAtUtc))
            .ToListAsync(ct);
    }

    public async Task<CmsBlockDto> UpsertCmsBlockAsync(string sellerId, UpsertCmsBlockRequest req, CancellationToken ct)
    {
        var block = await _db.CmsBlocks.FirstOrDefaultAsync(b => b.Key == req.Key.Trim(), ct);
        if (block is null)
        {
            block = new CmsBlock { Key = req.Key.Trim() };
            _db.CmsBlocks.Add(block);
        }
        block.TitleVi = req.TitleVi.Trim();
        block.TitleEn = req.TitleEn.Trim();
        block.BodyVi = req.BodyVi.Trim();
        block.BodyEn = req.BodyEn.Trim();
        block.IsPublished = req.IsPublished;
        block.UpdatedAtUtc = DateTimeOffset.UtcNow;
        block.UpdatedByUserId = sellerId;
        await _db.SaveChangesAsync(ct);
        return new CmsBlockDto(block.Key, block.TitleVi, block.TitleEn, block.BodyVi, block.BodyEn, block.IsPublished, block.UpdatedAtUtc);
    }

    public async Task<IReadOnlyList<PolicyDocumentDto>> ListPoliciesAsync(CancellationToken ct)
    {
        var docs = await _db.PolicyDocuments.Include(d => d.Versions).OrderBy(d => d.Slug).ToListAsync(ct);
        return docs.Select(d =>
        {
            var latest = d.Versions.OrderByDescending(v => v.VersionNumber).First();
            return new PolicyDocumentDto(d.Id, d.Slug, d.AuthorityScope, d.CurrentVersionNumber,
                latest.TitleVi, latest.TitleEn, latest.ContentVi, latest.ContentEn, latest.IsPublished, latest.CreatedAtUtc);
        }).ToList();
    }

    public async Task<PolicyDocumentDto> UpdatePolicyAsync(string slug, string actorId, string actorRole, UpdatePolicyRequest req, CancellationToken ct)
    {
        var doc = await _db.PolicyDocuments.Include(d => d.Versions).FirstOrDefaultAsync(d => d.Slug == slug, ct)
            ?? throw new KeyNotFoundException("Policy document not found.");

        if (doc.AuthorityScope == PolicyAuthorityScope.SellerCommercial && actorRole != AppRoles.Seller)
        {
            throw new UnauthorizedAccessException("Only Seller may edit SellerCommercial policies (ADR-08).");
        }
        if (doc.AuthorityScope == PolicyAuthorityScope.OwnerLegal && actorRole != AppRoles.Owner)
        {
            throw new UnauthorizedAccessException("Only Owner may edit OwnerLegal policies (ADR-08).");
        }

        var nextVer = doc.CurrentVersionNumber + 1;
        var ver = new PolicyVersion
        {
            PolicyDocumentId = doc.Id,
            VersionNumber = nextVer,
            TitleVi = req.TitleVi.Trim(),
            TitleEn = req.TitleEn.Trim(),
            ContentVi = req.ContentVi.Trim(),
            ContentEn = req.ContentEn.Trim(),
            IsPublished = req.PublishNow,
            EditedByUserId = actorId,
            EditedByRole = actorRole
        };
        _db.PolicyVersions.Add(ver);
        doc.CurrentVersionNumber = nextVer;

        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actorId,
            ActorRole = actorRole,
            EntityType = "PolicyDocument",
            EntityId = doc.Slug,
            Action = "UpdatePolicyVersion",
            DetailsJson = JsonSerializer.Serialize(new { nextVer, doc.AuthorityScope })
        });
        await _db.SaveChangesAsync(ct);

        return new PolicyDocumentDto(doc.Id, doc.Slug, doc.AuthorityScope, doc.CurrentVersionNumber,
            ver.TitleVi, ver.TitleEn, ver.ContentVi, ver.ContentEn, ver.IsPublished, ver.CreatedAtUtc);
    }

    // --- Analytics & Audit ---
    public async Task<AnalyticsSummaryDto> GetAnalyticsSummaryAsync(CancellationToken ct)
    {
        var orders = await _db.Orders.ToListAsync(ct);
        var shipments = await _db.Shipments.ToListAsync(ct);
        var lowStock = await _db.ProductVariants.CountAsync(v => v.IsActive && (v.OnHandQty - v.ReservedQty) <= v.LowStockThreshold, ct);
        var activeCustom = await _db.CustomDesignRequests.CountAsync(r => r.Status != CustomRequestStatus.Cancelled && r.Status != CustomRequestStatus.ConvertedToOrder, ct);

        return new AnalyticsSummaryDto(
            TotalOrders: orders.Count,
            PendingPaymentOrders: orders.Count(o => o.Status == OrderStatus.PendingPayment),
            ActiveCustomRequests: activeCustom,
            GrossOrderVolumeVnd: orders.Where(o => o.Status != OrderStatus.Cancelled).Sum(o => o.TotalAmountVnd),
            VerifiedPaymentsVnd: orders.Sum(o => o.PaidAmountVnd),
            TotalRefundedVnd: orders.Sum(o => o.RefundedAmountVnd),
            SellerShippingVarianceVnd: shipments.Sum(s => s.SellerVarianceVnd),
            LowStockVariantCount: lowStock,
            PendingCodShipmentsCount: shipments.Count(s => s.CodStatus == CodStatus.PendingCollection || s.CodStatus == CodStatus.CollectedPendingRemittance));
    }

    public async Task<PagedResult<AuditEventDto>> ListAuditEventsAsync(int page, int pageSize, CancellationToken ct)
    {
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var q = _db.AuditEvents.OrderByDescending(a => a.OccurredAtUtc);
        var total = await q.CountAsync(ct);
        var rows = await q.Skip((p - 1) * ps).Take(ps)
            .Select(a => new AuditEventDto(a.Id, a.ActorUserId, a.ActorRole, a.EntityType, a.EntityId, a.Action, a.DetailsJson, a.OccurredAtUtc))
            .ToListAsync(ct);
        return PaginationHelper.Create(rows, p, ps, total);
    }

    // --- Read-only Free AI Support ---
    public async Task<AiSupportQueryResponse> AskAiSupportAsync(AiSupportQueryRequest req, CancellationToken ct)
    {
        var settings = await _db.StoreSettings.FirstOrDefaultAsync(ct);
        if (settings is null || !settings.FreeAiAssistantEnabled)
        {
            return new AiSupportQueryResponse(
                Enabled: false,
                ProviderName: "Disabled",
                IsSimulated: false,
                IsReadOnly: true,
                Answer: req.Language == "en"
                    ? "AI assistant is currently disabled by the store. Please check our FAQ or contact the Seller directly."
                    : "Trợ lý AI hiện đang tắt. Vui lòng xem mục Hỏi đáp hoặc liên hệ trực tiếp với Tiệm.",
                CitedSources: new[] { "FallbackFaq" });
        }

        var catalogContext = await _db.Products
            .Where(p => p.IsPublished)
            .OrderByDescending(p => p.CreatedAtUtc)
            .Take(5)
            .Select(p => req.Language == "en" ? p.NameEn : p.NameVi)
            .ToListAsync(ct);

        var ans = await _ai.AnswerCustomerQuestionAsync(req.Question, req.Language, catalogContext, ct);
        return new AiSupportQueryResponse(true, ans.ProviderName, ans.IsSimulated, ans.IsReadOnly, ans.Answer, ans.CitedSources);
    }

    private static string MaskName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length <= 2) return "Khách hàng ***";
        return $"{name[0]}***{name[^1]}";
    }
}
