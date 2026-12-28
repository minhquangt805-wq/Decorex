using Decorex.Api.Domain.Entities;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Decorex.Api.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<SellerInvitation> SellerInvitations => Set<SellerInvitation>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<EmailVerificationToken> EmailVerificationTokens => Set<EmailVerificationToken>();
    public DbSet<PolicyAcceptanceRecord> PolicyAcceptanceRecords => Set<PolicyAcceptanceRecord>();
    public DbSet<StoreSettings> StoreSettings => Set<StoreSettings>();
    public DbSet<LocalityCatalogMeta> LocalityCatalogMeta => Set<LocalityCatalogMeta>();
    public DbSet<LocalityProvince> LocalityProvinces => Set<LocalityProvince>();
    public DbSet<LocalityWard> LocalityWards => Set<LocalityWard>();
    public DbSet<ProviderLocalityMapping> ProviderLocalityMappings => Set<ProviderLocalityMapping>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Occasion> Occasions => Set<Occasion>();
    public DbSet<RecipientGroup> RecipientGroups => Set<RecipientGroup>();
    public DbSet<PackingProfile> PackingProfiles => Set<PackingProfile>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<ProductOccasion> ProductOccasions => Set<ProductOccasion>();
    public DbSet<ProductRecipient> ProductRecipients => Set<ProductRecipient>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();
    public DbSet<InventoryMovement> InventoryMovements => Set<InventoryMovement>();
    public DbSet<LargeQuantityRequest> LargeQuantityRequests => Set<LargeQuantityRequest>();
    public DbSet<LargeQuantityProposal> LargeQuantityProposals => Set<LargeQuantityProposal>();
    public DbSet<WishlistItem> WishlistItems => Set<WishlistItem>();

    public DbSet<CustomDesignRequest> CustomDesignRequests => Set<CustomDesignRequest>();
    public DbSet<CustomDesignMessage> CustomDesignMessages => Set<CustomDesignMessage>();
    public DbSet<CustomDesignRevision> CustomDesignRevisions => Set<CustomDesignRevision>();
    public DbSet<CustomQuote> CustomQuotes => Set<CustomQuote>();
    public DbSet<FinishedProductProof> FinishedProductProofs => Set<FinishedProductProof>();
    public DbSet<CustomChangeProposal> CustomChangeProposals => Set<CustomChangeProposal>();
    public DbSet<CommercializationConsent> CommercializationConsents => Set<CommercializationConsent>();
    public DbSet<SupportConversation> SupportConversations => Set<SupportConversation>();
    public DbSet<SupportMessage> SupportMessages => Set<SupportMessage>();
    public DbSet<PrivateMediaAsset> PrivateMediaAssets => Set<PrivateMediaAsset>();

    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<CartItem> CartItems => Set<CartItem>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<PaymentObligation> PaymentObligations => Set<PaymentObligation>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();

    public DbSet<Shipment> Shipments => Set<Shipment>();
    public DbSet<ShipmentEvent> ShipmentEvents => Set<ShipmentEvent>();
    public DbSet<AddressAmendmentRequest> AddressAmendmentRequests => Set<AddressAmendmentRequest>();
    public DbSet<CodCollection> CodCollections => Set<CodCollection>();
    public DbSet<CodRemittance> CodRemittances => Set<CodRemittance>();
    public DbSet<AfterSalesCase> AfterSalesCases => Set<AfterSalesCase>();
    public DbSet<RefundRecord> RefundRecords => Set<RefundRecord>();

    public DbSet<ProductReview> ProductReviews => Set<ProductReview>();
    public DbSet<ReviewReport> ReviewReports => Set<ReviewReport>();
    public DbSet<MembershipTierRule> MembershipTierRules => Set<MembershipTierRule>();
    public DbSet<MembershipSnapshot> MembershipSnapshots => Set<MembershipSnapshot>();
    public DbSet<SpendLedgerEntry> SpendLedgerEntries => Set<SpendLedgerEntry>();
    public DbSet<LeaderboardRewardRule> LeaderboardRewardRules => Set<LeaderboardRewardRule>();
    public DbSet<LeaderboardPeriodHeader> LeaderboardPeriodHeaders => Set<LeaderboardPeriodHeader>();
    public DbSet<LeaderboardPeriodSnapshot> LeaderboardPeriodSnapshots => Set<LeaderboardPeriodSnapshot>();
    public DbSet<LeaderboardRewardGrant> LeaderboardRewardGrants => Set<LeaderboardRewardGrant>();
    public DbSet<Voucher> Vouchers => Set<Voucher>();
    public DbSet<VoucherRedemption> VoucherRedemptions => Set<VoucherRedemption>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ScheduledJobState> ScheduledJobStates => Set<ScheduledJobState>();
    public DbSet<CmsBlock> CmsBlocks => Set<CmsBlock>();
    public DbSet<CmsBlockVersion> CmsBlockVersions => Set<CmsBlockVersion>();
    public DbSet<PolicyDocument> PolicyDocuments => Set<PolicyDocument>();
    public DbSet<PolicyVersion> PolicyVersions => Set<PolicyVersion>();

    public DbSet<CloudflareAiDailyBudget> CloudflareAiDailyBudgets => Set<CloudflareAiDailyBudget>();
    public DbSet<CloudflareAiBudgetReservation> CloudflareAiBudgetReservations => Set<CloudflareAiBudgetReservation>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<CloudflareAiDailyBudget>().HasKey(x => x.DayUtc);
        builder.Entity<CloudflareAiBudgetReservation>().HasOne<CloudflareAiDailyBudget>()
            .WithMany().HasForeignKey(x => x.BudgetDayUtc).OnDelete(DeleteBehavior.Restrict);


        builder.Entity<LocalityProvince>(e =>
        {
            e.HasKey(x => x.Code);
            e.HasIndex(x => x.NormalizedName);
            e.HasMany(x => x.Wards).WithOne(w => w.Province).HasForeignKey(w => w.ProvinceCode);
        });

        builder.Entity<LocalityWard>(e =>
        {
            e.HasKey(x => x.Code);
            e.HasIndex(x => x.ProvinceCode);
            e.HasIndex(x => new { x.ProvinceCode, x.NormalizedName });
        });

        builder.Entity<EmailVerificationToken>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
        });

        builder.Entity<PolicyAcceptanceRecord>(e =>
        {
            e.HasIndex(x => new { x.UserId, x.PolicySlug, x.VersionNumber });
        });

        builder.Entity<ProviderLocalityMapping>()
            .HasIndex(x => new { x.ProviderName, x.ProvinceCode, x.WardCode })
            .IsUnique();

        builder.Entity<Category>().HasIndex(x => x.Slug).IsUnique();
        builder.Entity<Occasion>().HasIndex(x => x.Slug).IsUnique();
        builder.Entity<RecipientGroup>().HasIndex(x => x.Slug).IsUnique();
        builder.Entity<Product>().HasIndex(x => x.Slug).IsUnique();
        builder.Entity<Product>().HasIndex(x => x.NormalizedSearchText);
        builder.Entity<ProductVariant>().HasIndex(x => x.Sku).IsUnique();
        builder.Entity<ProductOccasion>().HasKey(x => new { x.ProductId, x.OccasionId });
        builder.Entity<ProductRecipient>().HasKey(x => new { x.ProductId, x.RecipientGroupId });
        builder.Entity<ProductImage>().HasIndex(x => new { x.ProductId, x.DisplayOrder });
        builder.Entity<InventoryMovement>().HasIndex(x => new { x.VariantId, x.CreatedAtUtc });
        builder.Entity<WishlistItem>().HasIndex(x => new { x.CustomerId, x.VariantId }).IsUnique();

        builder.Entity<Cart>().HasIndex(x => x.CustomerId).IsUnique();
        builder.Entity<CartItem>().HasIndex(x => new { x.CartId, x.VariantId }).IsUnique();

        builder.Entity<Order>().HasIndex(x => x.OrderNumber).IsUnique();
        builder.Entity<Order>()
            .HasIndex(x => new { x.CustomerId, x.IdempotencyKey })
            .IsUnique()
            .HasFilter("\"IdempotencyKey\" IS NOT NULL");
        builder.Entity<PaymentObligation>().HasIndex(x => x.PaymentReference).IsUnique();

        builder.Entity<PaymentTransaction>()
            .HasIndex(x => new { x.ProviderName, x.ProviderTransactionId })
            .IsUnique();

        builder.Entity<WebhookEvent>()
            .HasIndex(x => new { x.ProviderName, x.ExternalEventId })
            .IsUnique();

        builder.Entity<RefundRecord>().HasIndex(x => x.IdempotencyKey).IsUnique();
        builder.Entity<RefundRecord>().HasIndex(x => x.ExternalReference).IsUnique().HasFilter("\"ExternalReference\" IS NOT NULL");
        builder.Entity<PaymentTransaction>().HasOne<PaymentTransaction>().WithMany().HasForeignKey(x => x.ParentPaymentTransactionId).OnDelete(DeleteBehavior.Restrict);


        builder.Entity<Voucher>().HasIndex(x => x.Code).IsUnique();
        builder.Entity<VoucherRedemption>()
            .HasIndex(x => new { x.VoucherId, x.OrderId })
            .IsUnique();

        builder.Entity<MembershipTierRule>().HasIndex(x => x.Code).IsUnique();
        builder.Entity<MembershipSnapshot>()
            .HasIndex(x => new { x.CustomerId, x.YearMonth })
            .IsUnique();

        builder.Entity<SpendLedgerEntry>()
            .HasIndex(x => x.IdempotencyKey)
            .IsUnique();
        builder.Entity<SpendLedgerEntry>()
            .HasIndex(x => new { x.CustomerId, x.PeriodMonthKey });
        builder.Entity<SpendLedgerEntry>()
            .HasIndex(x => new { x.CustomerId, x.PeriodWeekKey });

        builder.Entity<LeaderboardRewardRule>()
            .HasIndex(x => new { x.PeriodType, x.RankPosition })
            .IsUnique();

        builder.Entity<LeaderboardPeriodHeader>()
            .HasIndex(x => new { x.PeriodType, x.PeriodKey })
            .IsUnique();

        builder.Entity<LeaderboardPeriodSnapshot>()
            .HasIndex(x => new { x.PeriodType, x.PeriodKey, x.CustomerId })
            .IsUnique();

        builder.Entity<LeaderboardRewardGrant>()
            .HasIndex(x => new { x.PeriodType, x.PeriodKey, x.RankPosition })
            .IsUnique();

        builder.Entity<OutboxMessage>()
            .HasIndex(x => x.DedupeKey)
            .IsUnique()
            .HasFilter("\"DedupeKey\" IS NOT NULL");

        builder.Entity<ProductReview>()
            .HasIndex(x => new { x.ProductId, x.OrderId, x.CustomerId })
            .IsUnique();

        builder.Entity<CmsBlock>().HasIndex(x => x.Key).IsUnique();
        builder.Entity<CmsBlockVersion>().HasIndex(x => new { x.CmsBlockId, x.VersionNumber }).IsUnique();
        builder.Entity<CmsBlockVersion>().HasOne<CmsBlock>().WithMany().HasForeignKey(x => x.CmsBlockId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<PolicyDocument>().HasIndex(x => x.Slug).IsUnique();
        builder.Entity<PolicyVersion>()
            .HasIndex(x => new { x.PolicyDocumentId, x.VersionNumber })
            .IsUnique();

        // Map canonical explicit keys; otherwise EF creates misleading nullable shadow CustomDesignRequestId columns.
        builder.Entity<CustomDesignRequest>().HasMany(x => x.Messages).WithOne().HasForeignKey(x => x.CustomRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CustomDesignRequest>().HasMany(x => x.Revisions).WithOne().HasForeignKey(x => x.CustomRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CustomDesignRequest>().HasMany(x => x.Quotes).WithOne().HasForeignKey(x => x.CustomRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CustomDesignRequest>().HasMany(x => x.Proofs).WithOne().HasForeignKey(x => x.CustomRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CustomDesignRequest>().HasMany(x => x.Amendments).WithOne().HasForeignKey(x => x.CustomRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CustomDesignRequest>().HasOne(x => x.CommercializationConsent).WithOne().HasForeignKey<CommercializationConsent>(x => x.CustomRequestId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<CustomDesignRevision>().HasIndex(x => new { x.CustomRequestId, x.VersionNumber }).IsUnique();
        builder.Entity<CustomQuote>().HasIndex(x => new { x.CustomRequestId, x.VersionNumber }).IsUnique();
        builder.Entity<FinishedProductProof>().HasIndex(x => new { x.CustomRequestId, x.VersionNumber }).IsUnique();

        builder.Entity<CommercializationConsent>()
            .HasIndex(x => x.CustomRequestId)
            .IsUnique();

        builder.Entity<LargeQuantityProposal>().HasIndex(x => new { x.RequestId, x.Version }).IsUnique();
        builder.Entity<LargeQuantityProposal>().HasOne<LargeQuantityRequest>().WithMany().HasForeignKey(x => x.RequestId).OnDelete(DeleteBehavior.Restrict);

        builder.Entity<CustomChangeProposal>()
            .HasIndex(x => new { x.CustomRequestId, x.VersionNumber })
            .IsUnique();

        builder.Entity<CustomDesignMessage>()
            .HasIndex(x => new { x.CustomRequestId, x.ClientMessageId })
            .IsUnique()
            .HasFilter("\"ClientMessageId\" IS NOT NULL");

        builder.Entity<SupportConversation>()
            .HasIndex(x => x.CustomerId)
            .IsUnique();

        builder.Entity<SupportMessage>()
            .HasIndex(x => new { x.ConversationId, x.SentAtUtc });

        builder.Entity<SupportMessage>()
            .HasIndex(x => new { x.ConversationId, x.ClientMessageId })
            .IsUnique()
            .HasFilter("\"ClientMessageId\" IS NOT NULL");

        // Wave 3B / 3C / A-P1-6: Durable dispatch parcel reference, outbox lease index, job state PK & missing unique/operational indexes
        builder.Entity<Shipment>()
            .HasIndex(x => x.ClientParcelReference)
            .IsUnique()
            .HasFilter("\"ClientParcelReference\" IS NOT NULL");

        builder.Entity<CodCollection>()
            .HasIndex(x => x.ShipmentId)
            .IsUnique();

        builder.Entity<CodRemittance>()
            .HasIndex(x => x.ShipmentId)
            .IsUnique();

        builder.Entity<AddressAmendmentRequest>()
            .HasIndex(x => new { x.OrderId, x.VersionNumber })
            .IsUnique();

        builder.Entity<CustomQuote>()
            .HasIndex(x => new { x.CustomRequestId, x.VersionNumber })
            .IsUnique();

        builder.Entity<StockReservation>()
            .HasIndex(x => new { x.IsCommitted, x.IsReleased, x.ExpiresAtUtc });

        builder.Entity<UserSession>()
            .HasIndex(x => new { x.UserId, x.IsRevoked });

        builder.Entity<OutboxMessage>()
            .HasIndex(x => new { x.Status, x.NextAttemptAtUtc, x.LeaseExpiresAtUtc });

        builder.Entity<ScheduledJobState>()
            .HasKey(x => x.JobKey);
    }
}
