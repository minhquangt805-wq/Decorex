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
    private readonly LoyaltyLeaderboardService _loyalty;

    public EngagementAndSupportService(
        AppDbContext db,
        IAiProvider ai,
        IHubContext<CommerceHub> hub,
        LoyaltyLeaderboardService loyalty)
    {
        _db = db;
        _ai = ai;
        _hub = hub;
        _loyalty = loyalty;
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
            return new ProductReviewDto(r.Id, r.ProductId, null, display, r.IsAnonymous, r.Rating, r.Comment, r.SellerReply, r.SellerRepliedAtUtc, r.CreatedAtUtc, r.IsMediaHidden ? Array.Empty<Guid>() : JsonSerializer.Deserialize<List<Guid>>(r.MediaIdsJson ?? "[]"), r.SupplementComment, r.IsMediaHidden ? Array.Empty<Guid>() : JsonSerializer.Deserialize<List<Guid>>(r.SupplementMediaIdsJson ?? "[]"));
        }).ToList();

        return PaginationHelper.Create(items, p, ps, total);
    }

    public async Task<IReadOnlyList<ReviewEligibleOrderDto>> ListReviewEligibleOrdersAsync(string customerId, Guid productId, CancellationToken ct)
    {
        var variants = _db.ProductVariants.Where(v => v.ProductId == productId).Select(v => v.Id);
        return await _db.Orders.Where(o => o.CustomerId == customerId &&
            (o.Status == OrderStatus.Delivered || o.Status == OrderStatus.Completed) &&
            o.Items.Any(i => i.VariantId.HasValue && variants.Contains(i.VariantId.Value)) &&
            !_db.ProductReviews.Any(r => r.CustomerId == customerId && r.ProductId == productId && r.OrderId == o.Id))
            .OrderByDescending(o => o.CreatedAtUtc).Take(100)
            .Select(o => new ReviewEligibleOrderDto(o.Id,o.OrderNumber,o.HasCustomItems)).ToListAsync(ct);
    }

    public async Task<PagedResult<ManagedReviewDto>> ListManagedReviewsAsync(string userId, bool seller, int page, int pageSize, CancellationToken ct)
    {
        var (p,ps)=PaginationHelper.Normalize(page,pageSize);
        var q=_db.ProductReviews.AsQueryable();
        if (!seller) q=q.Where(r=>r.CustomerId==userId);
        var total=await q.CountAsync(ct);
        var rows=await q.OrderByDescending(r=>r.CreatedAtUtc).Skip((p-1)*ps).Take(ps).ToListAsync(ct);
        var productIds=rows.Select(r=>r.ProductId).Distinct().ToList();
        var names=await _db.Products.Where(x=>productIds.Contains(x.Id)).ToDictionaryAsync(x=>x.Id,x=>x.NameVi,ct);
        return PaginationHelper.Create(rows.Select(r=>new ManagedReviewDto(r.Id,r.ProductId,r.OrderId,names.GetValueOrDefault(r.ProductId,"Sản phẩm"),
            r.Rating,r.Comment,r.SupplementComment,r.IsHidden,r.IsMediaHidden,r.ModerationReason,r.AppealNotes,r.AllowPublicCustomPhoto,r.SellerReply,r.CreatedAtUtc,
            JsonSerializer.Deserialize<List<Guid>>(r.MediaIdsJson??"[]")??[],JsonSerializer.Deserialize<List<Guid>>(r.SupplementMediaIdsJson??"[]")??[])).ToList(),p,ps,total);
    }

    public async Task<ProductReviewDto> CreateVerifiedReviewAsync(string customerId, CreateReviewRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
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
        var media = (req.MediaIds ?? new List<Guid>()).Distinct().ToList();
        if (media.Count > 10) throw new DomainException("TOO_MANY_ATTACHMENTS", "At most ten review images.");
        if (order.HasCustomItems && media.Count > 0 && !req.AllowPublicCustomPhoto)
            throw new DomainException("CUSTOM_PHOTO_CONSENT_REQUIRED", "Publishing custom-product photos requires explicit consent.");
        await PrivateMediaBinding.BindAsync(_db, media, customerId, review.Id, MediaAccessScope.PublicReview, true, ct);
        review.MediaIdsJson = media.Count > 0 ? JsonSerializer.Serialize(media) : null;
        _db.ProductReviews.Add(review);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var user = await _db.Users.FindAsync(new object[] { customerId }, ct);
        var display = review.IsAnonymous ? MaskName(user?.FullName ?? "Customer") : (user?.FullName ?? "Customer");
        return new ProductReviewDto(review.Id, review.ProductId, review.OrderId, display, review.IsAnonymous, review.Rating, review.Comment, null, null, review.CreatedAtUtc, media);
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
        if (string.IsNullOrWhiteSpace(req.Reason)) throw new DomainException("REVIEW_REPORT_REASON_REQUIRED", "A report requires a reason.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        if (!await _db.ProductReviews.AnyAsync(r => r.Id == reviewId && !r.IsHidden, ct)) throw new KeyNotFoundException("Review not found.");
        if (!await _db.ReviewReports.AnyAsync(r=>r.ReviewId==reviewId&&r.ReportedByUserId==userId&&!r.Resolved,ct))
        {
            _db.ReviewReports.Add(new ReviewReport { ReviewId = reviewId, ReportedByUserId = userId, Reason = req.Reason.Trim() });
            await _db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    // --- Membership, Vouchers & Leaderboard ---
    public async Task<IReadOnlyList<VoucherDto>> ListActiveVouchersAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return await _db.Vouchers
            .Where(v => v.IsActive && !v.IsPrivate && v.StartsAtUtc <= now && v.ExpiresAtUtc > now && v.UsedCount < v.UsageLimit)
            .OrderBy(v => v.MinOrderSubtotalVnd)
            .Select(v => new VoucherDto(v.Id, v.Code, v.TitleVi, v.TitleEn, v.DiscountType, v.DiscountValue, v.MaxDiscountVnd, v.MinOrderSubtotalVnd, v.UsageLimit, v.UsedCount, v.RequiredTierCode, v.IsActive, v.ExpiresAtUtc, v.Group, v.AllowCustomItems, v.PerCustomerLimit, v.IsPrivate, v.IncompatibleWithGroupsCsv))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<VoucherDto>> ListCustomerVoucherWalletAsync(string customerId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return await _db.Vouchers
            .Where(v => v.IsActive && v.StartsAtUtc <= now && v.ExpiresAtUtc > now && v.UsedCount < v.UsageLimit && (!v.IsPrivate || v.AssignedCustomerId == customerId))
            .OrderByDescending(v => v.IsPrivate)
            .ThenBy(v => v.MinOrderSubtotalVnd)
            .Select(v => new VoucherDto(v.Id, v.Code, v.TitleVi, v.TitleEn, v.DiscountType, v.DiscountValue, v.MaxDiscountVnd, v.MinOrderSubtotalVnd, v.UsageLimit, v.UsedCount, v.RequiredTierCode, v.IsActive, v.ExpiresAtUtc, v.Group, v.AllowCustomItems, v.PerCustomerLimit, v.IsPrivate, v.IncompatibleWithGroupsCsv))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<VoucherDto>> ListManagedVouchersAsync(CancellationToken ct) =>
        await _db.Vouchers.OrderByDescending(v=>v.StartsAtUtc)
            .Select(v=>new VoucherDto(v.Id,v.Code,v.TitleVi,v.TitleEn,v.DiscountType,v.DiscountValue,v.MaxDiscountVnd,v.MinOrderSubtotalVnd,v.UsageLimit,v.UsedCount,v.RequiredTierCode,v.IsActive,v.ExpiresAtUtc,v.Group,v.AllowCustomItems,v.PerCustomerLimit,v.IsPrivate,v.IncompatibleWithGroupsCsv,v.StartsAtUtc,v.AssignedCustomerId)).ToListAsync(ct);

    public async Task<VoucherDto> CreateVoucherAsync(string sellerId, CreateVoucherRequest req, CancellationToken ct)
    {
        var code = req.Code.Trim().ToUpperInvariant();
        if (req.StartsAtUtc >= req.ExpiresAtUtc || req.ExpiresAtUtc <= DateTimeOffset.UtcNow)
            throw new DomainException("INVALID_VOUCHER_TIME","Voucher expiration must be after its start and in the future.");
        if (req.DiscountType == VoucherDiscountType.Percentage && req.DiscountValue > 100 || req.MaxDiscountVnd is <=0)
            throw new DomainException("INVALID_VOUCHER_DISCOUNT","Percentages cannot exceed 100 and discount caps must be positive.");
        if (!string.IsNullOrWhiteSpace(req.RequiredTierCode) && !await _db.MembershipTierRules.AnyAsync(t=>t.Code==req.RequiredTierCode,ct))
            throw new DomainException("INVALID_VOUCHER_TIER","Required membership tier is not configured.");
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        if (await _db.Vouchers.AnyAsync(v => v.Code == code, ct))
        {
            throw new DomainException("DUPLICATE_VOUCHER", "Voucher code already exists.", StatusCodes.Status409Conflict);
        }

        var assignedId = string.IsNullOrWhiteSpace(req.AssignedCustomerId) ? null : req.AssignedCustomerId.Trim();
        if (req.IsPrivate != (assignedId is not null))
            throw new DomainException("INVALID_VOUCHER_AUDIENCE", "A private account grant requires exactly one assigned customer.");
        if (assignedId is not null && !await (from u in _db.Users join ur in _db.UserRoles on u.Id equals ur.UserId join r in _db.Roles on ur.RoleId equals r.Id
            where u.Id == assignedId && u.IsActive && r.Name == AppRoles.Customer select u.Id).AnyAsync(ct))
            throw new DomainException("INVALID_VOUCHER_RECIPIENT", "Private voucher recipient must be an active Customer.");
        var v = new Voucher
        {
            Code = code,
            TitleVi = req.TitleVi.Trim(),
            TitleEn = req.TitleEn.Trim(),
            Group = req.Group,
            DiscountType = req.DiscountType,
            DiscountValue = req.DiscountValue,
            MaxDiscountVnd = req.MaxDiscountVnd,
            MinOrderSubtotalVnd = req.MinOrderSubtotalVnd,
            UsageLimit = req.UsageLimit,
            PerCustomerLimit = req.PerCustomerLimit,
            AllowCustomItems = req.AllowCustomItems,
            IsPrivate = req.IsPrivate,
            AssignedCustomerId = assignedId,
            IncompatibleWithGroupsCsv = string.IsNullOrWhiteSpace(req.IncompatibleWithGroupsCsv) ? null : req.IncompatibleWithGroupsCsv.Trim(),
            RequiredTierCode = req.RequiredTierCode,
            StartsAtUtc = req.StartsAtUtc,
            ExpiresAtUtc = req.ExpiresAtUtc,
            IsActive = true
        };
        _db.Vouchers.Add(v);
        if (assignedId is not null)
            await CommerceNotifications.ToAccountAsync(_db, assignedId, AppRoles.Customer, "N34", $"{v.Id}:grant", "Voucher", v.Id.ToString(),
                "/account/vouchers", "Bạn nhận được voucher riêng", "You received a private voucher", CommerceNotifications.EmailMode.Optional, ct);
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new VoucherDto(v.Id, v.Code, v.TitleVi, v.TitleEn, v.DiscountType, v.DiscountValue, v.MaxDiscountVnd, v.MinOrderSubtotalVnd, v.UsageLimit, v.UsedCount, v.RequiredTierCode, v.IsActive, v.ExpiresAtUtc, v.Group, v.AllowCustomItems, v.PerCustomerLimit, v.IsPrivate, v.IncompatibleWithGroupsCsv);
    }

    public async Task<MembershipSummaryDto> GetCustomerMembershipAsync(string customerId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var (_, curMonthKey) = LoyaltyLeaderboardService.GetVietnamPeriodKeys(now);

        var rules = await _db.MembershipTierRules.OrderBy(r => r.MinMonthlySpendVnd).ToListAsync(ct);

        var (activeTierCode, tierAssessmentPending) = await LoyaltyLeaderboardService.ResolveFinalizedTierAsync(_db, customerId, now, ct);

        // Projected current-month qualifying spend strictly from signed SpendLedgerEntries in current VN month, clamped at 0
        var curRaw = await _db.SpendLedgerEntries
            .Where(e => e.CustomerId == customerId && e.PeriodMonthKey == curMonthKey)
            .SumAsync(e => (long?)e.SignedAmountVnd, ct) ?? 0;
        var curClamped = Math.Max(0, curRaw);

        var projectedRule = rules.LastOrDefault(r => curClamped >= r.MinMonthlySpendVnd)
            ?? new MembershipTierRule { Code = "BRONZE", MinMonthlySpendVnd = 0 };
        var next = rules.FirstOrDefault(r => r.MinMonthlySpendVnd > projectedRule.MinMonthlySpendVnd);

        return new MembershipSummaryDto(
            customerId,
            curMonthKey,
            curClamped,
            activeTierCode,
            next?.Code ?? projectedRule.Code,
            next is null ? 0 : Math.Max(0, next.MinMonthlySpendVnd - curClamped), tierAssessmentPending);
    }

    public async Task<IReadOnlyList<LeaderboardEntryDto>> GetLeaderboardAsync(CancellationToken ct)
    {
        // A-P0-8: Strictly unified with canonical LoyaltyLeaderboardService (VN SpendLedger + tie-break + consent)
        var canonical = await _loyalty.GetPublicLeaderboardAsync(LeaderboardPeriodType.Monthly, periodKey: null, topN: 10, ct);
        return canonical
            .Select(e => new LeaderboardEntryDto(
                e.RankPosition,
                e.IsOptedOut ? "Hidden (Opted Out)" : (e.DisplayName ?? string.Empty),
                e.ClampedSpendVnd ?? 0,
                e.TierCode ?? string.Empty))
            .ToList();
    }

    // --- Notifications ---
    private IQueryable<Notification> AuthorizedNotifications(string userId)
    {
        var roles = from assignment in _db.UserRoles
            join role in _db.Roles on assignment.RoleId equals role.Id
            where assignment.UserId == userId select role.Name;
        return _db.Notifications.Where(n => n.RecipientUserId == userId && n.IsWebVisible &&
            (n.RequiredRole == null || roles.Contains(n.RequiredRole)) &&
            _db.Users.Any(u => u.Id == userId && u.IsActive));
    }

    public async Task<IReadOnlyList<NotificationDto>> ListNotificationsAsync(string userId, CancellationToken ct) =>
        await AuthorizedNotifications(userId)
            .OrderByDescending(n => n.CreatedAtUtc)
            .Take(50)
            .Select(n => new NotificationDto(n.Id, n.Category, n.TitleVi, n.TitleEn, n.BodyVi, n.BodyEn, n.ActionUrl, n.IsRead, n.CreatedAtUtc))
            .ToListAsync(ct);

    public async Task MarkNotificationReadAsync(string userId, Guid notificationId, CancellationToken ct)
    {
        var n = await AuthorizedNotifications(userId).FirstOrDefaultAsync(x => x.Id == notificationId, ct)
            ?? throw new KeyNotFoundException("Notification not found.");
        n.IsRead = true;
        await _db.SaveChangesAsync(ct);
    }

    public async Task MarkAllNotificationsReadAsync(string userId, CancellationToken ct)
    {
        await AuthorizedNotifications(userId)
            .Where(x => !x.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);
    }

    // --- CMS & Policies (AuthorityScope enforced per ADR-08 / A07) ---
    public async Task<IReadOnlyList<CmsBlockDto>> ListCmsBlocksAsync(bool includeDrafts, CancellationToken ct)
    {
        var rows = await (from block in _db.CmsBlocks
            where includeDrafts || block.IsPublished
            join version in _db.CmsBlockVersions on new { Id = block.Id, Number = includeDrafts ? block.CurrentVersionNumber : block.PublishedVersionNumber }
                equals new { Id = version.CmsBlockId, Number = version.VersionNumber } into versions
            from version in versions.DefaultIfEmpty()
            orderby block.Key
            select new { block, version }).ToListAsync(ct);
        return rows.Select(row => row.version is not null
            ? new CmsBlockDto(row.block.Key, row.version.TitleVi, row.version.TitleEn, row.version.BodyVi, row.version.BodyEn, row.version.IsPublished,
                row.version.CreatedAtUtc, row.version.VersionNumber, row.block.PublishedVersionNumber, row.version.EffectiveAtUtc)
            : new CmsBlockDto(row.block.Key, row.block.TitleVi, row.block.TitleEn, row.block.BodyVi, row.block.BodyEn,
                row.block.IsPublished, row.block.UpdatedAtUtc)).ToList();
    }

    public async Task<CmsBlockDto> UpsertCmsBlockAsync(string sellerId, UpsertCmsBlockRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var now = DateTimeOffset.UtcNow;
        if ((req.UnpublishNow && (req.IsPublished || req.EffectiveAtUtc.HasValue)) || (req.EffectiveAtUtc.HasValue && (req.IsPublished || req.EffectiveAtUtc <= now)))
            throw new DomainException("INVALID_CMS_SCHEDULE", "A scheduled version must be in the future and not already published.");
        var block = await _db.CmsBlocks.FirstOrDefaultAsync(b => b.Key == req.Key.Trim(), ct);
        if (block is null) { block = new CmsBlock { Key = req.Key.Trim(), IsPublished = false }; _db.CmsBlocks.Add(block); }
        else if (block.CurrentVersionNumber == 0)
        {
            block.CurrentVersionNumber = 1; block.PublishedVersionNumber = block.IsPublished ? 1 : 0;
            _db.CmsBlockVersions.Add(new CmsBlockVersion { CmsBlockId = block.Id, VersionNumber = 1, TitleVi = block.TitleVi,
                TitleEn = block.TitleEn, BodyVi = block.BodyVi, BodyEn = block.BodyEn, IsPublished = block.IsPublished,
                EffectiveAtUtc = block.IsPublished ? block.UpdatedAtUtc : null, CreatedAtUtc = block.UpdatedAtUtc, EditedByUserId = block.UpdatedByUserId ?? "system:legacy" });
        }
        var next = ++block.CurrentVersionNumber;
        var version = new CmsBlockVersion { CmsBlockId = block.Id, VersionNumber = next, TitleVi = req.TitleVi.Trim(), TitleEn = req.TitleEn.Trim(),
            BodyVi = req.BodyVi.Trim(), BodyEn = req.BodyEn.Trim(), EffectiveAtUtc = req.IsPublished || req.UnpublishNow ? now : req.EffectiveAtUtc, EditedByUserId = sellerId };
        _db.CmsBlockVersions.Add(version);
        if (req.IsPublished) ApplyCmsVersion(block, version, now);
        else if (req.UnpublishNow) { block.IsPublished = false; block.PublishedVersionNumber = next; block.UpdatedAtUtc = now; block.UpdatedByUserId = sellerId; }
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new CmsBlockDto(block.Key, version.TitleVi, version.TitleEn, version.BodyVi, version.BodyEn, version.IsPublished,
            version.CreatedAtUtc, next, block.PublishedVersionNumber, version.EffectiveAtUtc);
    }

    internal static void ApplyCmsVersion(CmsBlock block, CmsBlockVersion version, DateTimeOffset now)
    {
        if (version.VersionNumber <= block.PublishedVersionNumber || version.EffectiveAtUtc > now) return;
        version.IsPublished = true; version.EffectiveAtUtc ??= now;
        block.TitleVi = version.TitleVi; block.TitleEn = version.TitleEn; block.BodyVi = version.BodyVi; block.BodyEn = version.BodyEn;
        block.IsPublished = true; block.PublishedVersionNumber = version.VersionNumber; block.UpdatedAtUtc = now; block.UpdatedByUserId = version.EditedByUserId;
    }

    public async Task<IReadOnlyList<PolicyDocumentDto>> ListPoliciesAsync(bool includeDrafts, CancellationToken ct)
    {
        var docs = await _db.PolicyDocuments.Include(d => d.Versions).OrderBy(d => d.Slug).ToListAsync(ct);
        var result = new List<PolicyDocumentDto>();
        foreach (var d in docs)
        {
            PolicyVersion? selected = includeDrafts
                ? d.Versions.OrderByDescending(v => v.VersionNumber).FirstOrDefault()
                : d.Versions.Where(v => v.IsPublished && v.VersionNumber == d.PublishedVersionNumber).FirstOrDefault();

            if (selected is null) continue;

            result.Add(new PolicyDocumentDto(
                d.Id, d.Slug, d.AuthorityScope,
                includeDrafts ? d.CurrentVersionNumber : selected.VersionNumber,
                selected.TitleVi, selected.TitleEn, selected.ContentVi, selected.ContentEn,
                selected.IsPublished, selected.CreatedAtUtc,
                d.PublishedVersionNumber, d.RequiredForRegistration, selected.ContentHashSha256, selected.EffectiveAtUtc, selected.RequiresReacceptance));
        }
        return result;
    }

    public async Task<IReadOnlyList<RegistrationPolicyItemDto>> GetRegistrationPoliciesAsync(CancellationToken ct)
    {
        var docs = await _db.PolicyDocuments
            .Include(d => d.Versions)
            .Where(d => d.RequiredForRegistration && d.PublishedVersionNumber > 0)
            .OrderBy(d => d.Slug)
            .ToListAsync(ct);

        var items = new List<RegistrationPolicyItemDto>();
        foreach (var doc in docs)
        {
            var ver = doc.Versions.FirstOrDefault(v => v.VersionNumber == doc.PublishedVersionNumber && v.IsPublished);
            if (ver is null) continue;
            var hash = string.IsNullOrWhiteSpace(ver.ContentHashSha256)
                ? CoreBootstrapSeeder.ComputePolicyHash(ver.TitleVi, ver.TitleEn, ver.ContentVi, ver.ContentEn)
                : ver.ContentHashSha256;
            items.Add(new RegistrationPolicyItemDto(
                doc.Id, ver.Id, doc.Slug, ver.VersionNumber, hash,
                ver.TitleVi, ver.TitleEn, ver.ContentVi, ver.ContentEn));
        }
        return items;
    }

    public async Task<PolicyDocumentDto> UpdatePolicyAsync(string slug, string actorId, string actorRole, UpdatePolicyRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var now = DateTimeOffset.UtcNow;
        if (req.EffectiveAtUtc.HasValue && (req.PublishNow || req.EffectiveAtUtc.Value <= now))
            throw new DomainException("INVALID_POLICY_SCHEDULE", "Scheduled effective time must be in the future and cannot be combined with PublishNow.");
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
        var titleVi = req.TitleVi.Trim();
        var titleEn = req.TitleEn.Trim();
        var contentVi = req.ContentVi.Trim();
        var contentEn = req.ContentEn.Trim();
        var hash = CoreBootstrapSeeder.ComputePolicyHash(titleVi, titleEn, contentVi, contentEn);

        var ver = new PolicyVersion
        {
            PolicyDocumentId = doc.Id,
            VersionNumber = nextVer,
            TitleVi = titleVi,
            TitleEn = titleEn,
            ContentVi = contentVi,
            ContentEn = contentEn,
            ContentHashSha256 = hash,
            IsPublished = false,
            EffectiveAtUtc = req.PublishNow ? now : req.EffectiveAtUtc,
            RequiresReacceptance = req.RequiresReacceptance || (doc.AuthorityScope == PolicyAuthorityScope.OwnerLegal &&
                doc.Versions.Any(v => v.VersionNumber == doc.PublishedVersionNumber && v.ContentHashSha256 != hash)),
            EditedByUserId = actorId,
            EditedByRole = actorRole
        };
        _db.PolicyVersions.Add(ver);
        doc.CurrentVersionNumber = nextVer;
        if (req.PublishNow) await PolicyPublication.ActivateAsync(_db, doc, ver, now, ct);

        _db.AuditEvents.Add(new AuditEvent
        {
            ActorUserId = actorId,
            ActorRole = actorRole,
            EntityType = "PolicyDocument",
            EntityId = doc.Slug,
            Action = req.PublishNow ? "PublishPolicyVersion" : "SavePolicyDraftVersion",
            DetailsJson = JsonSerializer.Serialize(new { nextVer, doc.PublishedVersionNumber, req.PublishNow, doc.AuthorityScope })
        });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return new PolicyDocumentDto(doc.Id, doc.Slug, doc.AuthorityScope, doc.CurrentVersionNumber,
            ver.TitleVi, ver.TitleEn, ver.ContentVi, ver.ContentEn, ver.IsPublished, ver.CreatedAtUtc,
            doc.PublishedVersionNumber, doc.RequiredForRegistration, ver.ContentHashSha256, ver.EffectiveAtUtc, ver.RequiresReacceptance);
    }

    public async Task AcceptPolicyVersionAsync(string slug, string userId, AcceptPolicyVersionRequest req, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(9042001);", ct);
        var doc = await _db.PolicyDocuments.Include(x => x.Versions).SingleOrDefaultAsync(x => x.Slug == slug, ct)
            ?? throw new KeyNotFoundException("Policy not found.");
        var ver = doc.Versions.SingleOrDefault(v => v.IsPublished && v.VersionNumber == doc.PublishedVersionNumber);
        if (ver is null || req.VersionNumber != ver.VersionNumber || !string.Equals(req.ContentHashSha256, ver.ContentHashSha256, StringComparison.OrdinalIgnoreCase))
            throw new DomainException("POLICY_VERSION_CHANGED", "Review the current effective policy and its content before acceptance.", StatusCodes.Status409Conflict);
        if (!await _db.PolicyAcceptanceRecords.AnyAsync(x => x.UserId == userId && x.PolicyVersionId == ver.Id, ct))
            _db.PolicyAcceptanceRecords.Add(new PolicyAcceptanceRecord { UserId = userId, PolicyDocumentId = doc.Id, PolicyVersionId = ver.Id,
                PolicySlug = doc.Slug, VersionNumber = ver.VersionNumber, ContentHashSha256 = ver.ContentHashSha256, Language = req.Language, Context = "Reacceptance" });
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // --- Analytics & Audit ---
    public async Task<AnalyticsSummaryDto> GetAnalyticsSummaryAsync(CancellationToken ct)
    {
        var orders = await _db.Orders.ToListAsync(ct);
        var shipments = await _db.Shipments.ToListAsync(ct);
        var lowStock = await _db.ProductVariants.CountAsync(
            v => v.IsActive && (v.OnHandQty - v.ReservedQty - v.CommittedQty) <= v.LowStockThreshold, ct);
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
    public async Task<AiSupportQueryResponse> AskAiSupportAsync(AiSupportQueryRequest req, string? userId, bool isCustomer, CancellationToken ct)
    {
        var isEn = string.Equals(req.Language, "en", StringComparison.OrdinalIgnoreCase);
        if ((req.OrderId.HasValue ? 1 : 0) + (req.ProductId.HasValue ? 1 : 0) + (!string.IsNullOrWhiteSpace(req.FaqKey) ? 1 : 0) > 1)
            throw new DomainException("AI_CONTEXT_AMBIGUOUS", "Choose exactly one order, product, or FAQ context.");
        // Authenticated order facts are answered locally, never transmitted to the external language model.
        if (req.OrderId.HasValue)
        {
            if (string.IsNullOrWhiteSpace(userId)) throw new DomainException("AUTHENTICATION_REQUIRED", "Sign in before asking about an order.", StatusCodes.Status401Unauthorized);
            if (!isCustomer) throw new UnauthorizedAccessException("Only the owning customer may ask about a private order.");
            var order = await _db.Orders.AsNoTracking().Where(o => o.Id == req.OrderId && o.CustomerId == userId)
                .Select(o => new { o.Status, o.PaidAmountVnd, o.TotalAmountVnd, o.RefundedAmountVnd }).SingleOrDefaultAsync(ct)
                ?? throw new KeyNotFoundException("Order not found.");
            var answer = isEn ? $"Verified order status: {order.Status}. Paid: {order.PaidAmountVnd:N0} VND. Outstanding: {Math.Max(0, order.TotalAmountVnd-order.PaidAmountVnd):N0} VND. Executed refunds: {order.RefundedAmountVnd:N0} VND. This is a read-only view; no action was taken."
                : $"Trạng thái đơn đã xác minh: {order.Status}. Đã ghi nhận: {order.PaidAmountVnd:N0} VND. Còn phải trả: {Math.Max(0, order.TotalAmountVnd-order.PaidAmountVnd):N0} VND. Đã thực hiện hoàn tiền: {order.RefundedAmountVnd:N0} VND. Không thay đổi đơn hàng.";
            return new AiSupportQueryResponse(true, "LocalVerifiedOrderFacts", false, true, answer, new[] { $"/account/orders/{req.OrderId}" });
        }
        if (req.ProductId.HasValue)
        {
            var product = await _db.Products.AsNoTracking().Include(p => p.Variants).SingleOrDefaultAsync(p => p.Id == req.ProductId && p.IsPublished && !p.IsDiscontinued, ct)
                ?? throw new KeyNotFoundException("Published product not found.");
            var variants = product.Variants.Where(v => v.IsActive).ToArray();
            var name = isEn && !string.IsNullOrWhiteSpace(product.NameEn) ? product.NameEn : product.NameVi;
            var prices = variants.Select(v => v.PriceVnd).ToArray();
            var price = prices.Length == 0 ? (isEn ? "Contact store for a quote" : "Liên hệ Tiệm để báo giá") : prices.Min() == prices.Max() ? $"{prices.Min():N0} VND" : $"{prices.Min():N0}–{prices.Max():N0} VND";
            var available = product.Kind == ProductKind.CustomTemplate ? (isEn ? "Custom design" : "Thiết kế riêng") :
                variants.Any(v => v.AvailableQty > 0) ? (isEn ? "In stock" : "Có sẵn") :
                variants.Any(v => v.AllowBackorder && v.BackorderCapacityLimit > v.BackorderUsedQty) ? (isEn ? "Made to order" : "Nhận đặt làm") : (isEn ? "Currently unavailable" : "Hiện chưa có hàng");
            return new AiSupportQueryResponse(true, "LocalVerifiedCatalogFacts", false, true,
                isEn ? $"{name}. Published price: {price}. Availability: {available}. Checkout rechecks availability and final price."
                     : $"{name}. Giá công khai: {price}. Tình trạng: {available}. Khi đặt hàng hệ thống sẽ kiểm tra lại giá và tình trạng.",
                new[] { $"/product/{product.Slug}" });
        }
        var faq = await _db.CmsBlocks.AsNoTracking().Where(b => b.IsPublished && b.Key.StartsWith("faq"))
            .OrderBy(b => b.Key).Take(40).ToListAsync(ct);
        static string MatchText(string? text) => System.Text.RegularExpressions.Regex.Replace(TextNormalizer.NormalizeSearch(text), @"[^a-z0-9 ]", " ").Trim();
        var questionKey = MatchText(req.Question);
        var directFaq = !string.IsNullOrWhiteSpace(req.FaqKey)
            ? faq.FirstOrDefault(f => string.Equals(f.Key, req.FaqKey.Trim(), StringComparison.OrdinalIgnoreCase))
            : faq.FirstOrDefault(f => questionKey.Length >= 4 && (questionKey == MatchText(f.TitleVi) || questionKey == MatchText(f.TitleEn)));
        if (!string.IsNullOrWhiteSpace(req.FaqKey) && directFaq is null) throw new KeyNotFoundException("Published FAQ not found.");
        if (directFaq is not null)
        {
            var response = isEn && !string.IsNullOrWhiteSpace(directFaq.BodyEn) ? directFaq.BodyEn : directFaq.BodyVi;
            return new AiSupportQueryResponse(true, "LocalPublishedFaq", false, true, response, new[] { $"CMS:{directFaq.Key}" });
        }
        var policies = await ListPoliciesAsync(false, ct);
        var fallback = faq.Count == 0
            ? (isEn ? "Please view our published policies or contact the Seller. No order or payment has been modified." : "Vui lòng xem chính sách công khai hoặc liên hệ Tiệm. Không có đơn hàng hay giao dịch nào bị thay đổi.")
            : string.Join("\n", faq.Take(5).Select(f => $"{(isEn && !string.IsNullOrWhiteSpace(f.TitleEn) ? f.TitleEn : f.TitleVi)}: {(isEn && !string.IsNullOrWhiteSpace(f.BodyEn) ? f.BodyEn : f.BodyVi)}"));
        AiSupportQueryResponse Fallback(string provider) => new(false, provider, false, true, fallback, faq.Take(5).Select(f => $"CMS:{f.Key}").Append("/policies").ToArray());
        var settings = await _db.StoreSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        if (settings is null || !settings.FreeAiAssistantEnabled || _ai.ProviderName == "Disabled" || settings.AiProviderMode is "Disabled" or "SandboxPendingCredentials")
            return Fallback("Disabled");
        if (_ai.ProviderName == CloudflareWorkersAiFreeAdapter.Mode && !string.Equals(settings.AiProviderMode, CloudflareWorkersAiFreeAdapter.Mode, StringComparison.OrdinalIgnoreCase))
            return Fallback("ProviderNotActivated");
        if (!_ai.IsSimulated && !req.ConsentToExternalAi)
            return Fallback("ExternalAiConsentRequired");
        if (!_ai.IsSimulated && System.Text.RegularExpressions.Regex.IsMatch(req.Question, @"(?i)([A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}|(?:\+?84|0)[0-9 .-]{8,}|ORD-[0-9A-Z-]+|\b[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}\b)"))
            return Fallback("PrivateQuestionUseLocalSupport");
        var catalogContext = await _db.Products.AsNoTracking().Where(p => p.IsPublished && !p.IsDiscontinued)
            .OrderByDescending(p => p.CreatedAtUtc).Take(5)
            .Select(p => isEn && p.NameEn != "" ? p.NameEn : p.NameVi).ToListAsync(ct);
        catalogContext.AddRange(faq.Select(f => $"FAQ {f.Key}: {(isEn && f.BodyEn != "" ? f.BodyEn : f.BodyVi)}"));
        catalogContext.AddRange(policies.Take(5).Select(p => $"Policy {p.Slug}: {(isEn && p.ContentEn != "" ? p.ContentEn : p.ContentVi)}"));
        var terms = questionKey.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length >= 3).Distinct().ToArray();
        var ranked = catalogContext.OrderByDescending(s => terms.Count(t => MatchText(s).Split(' ').Contains(t))).Take(5);
        var context = new List<string>();
        int remainingChars = 1400;
        foreach (var fact in ranked)
        {
            if (remainingChars <= 0) break;
            var snippet = fact[..Math.Min(fact.Length, Math.Min(remainingChars, 400))];
            context.Add(snippet); remainingChars -= snippet.Length;
        }
        try
        {
            var ans = await _ai.AnswerCustomerQuestionAsync(req.Question, req.Language, context, ct);
            return new AiSupportQueryResponse(true, ans.ProviderName, ans.IsSimulated, true, ans.Answer,
                faq.Select(f => $"CMS:{f.Key}").Concat(policies.Take(5).Select(p => $"/policies/{p.Slug}")).Append("/catalog/products").ToArray());
        }
        catch (ExternalProviderException) { return Fallback("ProviderUnavailable"); }
        catch (HttpRequestException) { return Fallback("ProviderUnavailable"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Fallback("ProviderUnavailable"); }
    }

    private static string MaskName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length <= 2) return "Khách hàng ***";
        return $"{name[0]}***{name[^1]}";
    }
}
