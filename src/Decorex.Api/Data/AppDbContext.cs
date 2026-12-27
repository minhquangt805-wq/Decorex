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
    public DbSet<StoreSettings> StoreSettings => Set<StoreSettings>();
    public DbSet<LocalityProvince> LocalityProvinces => Set<LocalityProvince>();
    public DbSet<LocalityWard> LocalityWards => Set<LocalityWard>();
    public DbSet<ProviderLocalityMapping> ProviderLocalityMappings => Set<ProviderLocalityMapping>();
    public DbSet<CustomerAddress> CustomerAddresses => Set<CustomerAddress>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Occasion> Occasions => Set<Occasion>();
    public DbSet<PackingProfile> PackingProfiles => Set<PackingProfile>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();

    public DbSet<CustomDesignRequest> CustomDesignRequests => Set<CustomDesignRequest>();
    public DbSet<CustomDesignMessage> CustomDesignMessages => Set<CustomDesignMessage>();
    public DbSet<CustomDesignRevision> CustomDesignRevisions => Set<CustomDesignRevision>();
    public DbSet<CustomQuote> CustomQuotes => Set<CustomQuote>();
    public DbSet<FinishedProductProof> FinishedProductProofs => Set<FinishedProductProof>();
    public DbSet<CommercializationConsent> CommercializationConsents => Set<CommercializationConsent>();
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
    public DbSet<CodCollection> CodCollections => Set<CodCollection>();
    public DbSet<CodRemittance> CodRemittances => Set<CodRemittance>();
    public DbSet<AfterSalesCase> AfterSalesCases => Set<AfterSalesCase>();
    public DbSet<RefundRecord> RefundRecords => Set<RefundRecord>();

    public DbSet<ProductReview> ProductReviews => Set<ProductReview>();
    public DbSet<ReviewReport> ReviewReports => Set<ReviewReport>();
    public DbSet<MembershipTierRule> MembershipTierRules => Set<MembershipTierRule>();
    public DbSet<MembershipSnapshot> MembershipSnapshots => Set<MembershipSnapshot>();
    public DbSet<Voucher> Vouchers => Set<Voucher>();
    public DbSet<VoucherRedemption> VoucherRedemptions => Set<VoucherRedemption>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<CmsBlock> CmsBlocks => Set<CmsBlock>();
    public DbSet<PolicyDocument> PolicyDocuments => Set<PolicyDocument>();
    public DbSet<PolicyVersion> PolicyVersions => Set<PolicyVersion>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<LocalityProvince>(e =>
        {
            e.HasKey(x => x.Code);
            e.HasMany(x => x.Wards).WithOne(w => w.Province).HasForeignKey(w => w.ProvinceCode);
        });

        builder.Entity<LocalityWard>(e =>
        {
            e.HasKey(x => x.Code);
            e.HasIndex(x => x.ProvinceCode);
        });

        builder.Entity<ProviderLocalityMapping>()
            .HasIndex(x => new { x.ProviderName, x.ProvinceCode, x.WardCode })
            .IsUnique();

        builder.Entity<Category>().HasIndex(x => x.Slug).IsUnique();
        builder.Entity<Occasion>().HasIndex(x => x.Slug).IsUnique();
        builder.Entity<Product>().HasIndex(x => x.Slug).IsUnique();
        builder.Entity<ProductVariant>().HasIndex(x => x.Sku).IsUnique();

        builder.Entity<Cart>().HasIndex(x => x.CustomerId).IsUnique();
        builder.Entity<CartItem>().HasIndex(x => new { x.CartId, x.VariantId }).IsUnique();

        builder.Entity<Order>().HasIndex(x => x.OrderNumber).IsUnique();
        builder.Entity<PaymentObligation>().HasIndex(x => x.PaymentReference).IsUnique();

        builder.Entity<PaymentTransaction>()
            .HasIndex(x => new { x.ProviderName, x.ProviderTransactionId })
            .IsUnique();

        builder.Entity<WebhookEvent>()
            .HasIndex(x => new { x.ProviderName, x.ExternalEventId })
            .IsUnique();

        builder.Entity<RefundRecord>().HasIndex(x => x.IdempotencyKey).IsUnique();

        builder.Entity<Voucher>().HasIndex(x => x.Code).IsUnique();
        builder.Entity<VoucherRedemption>()
            .HasIndex(x => new { x.VoucherId, x.OrderId })
            .IsUnique();

        builder.Entity<MembershipTierRule>().HasIndex(x => x.Code).IsUnique();
        builder.Entity<MembershipSnapshot>()
            .HasIndex(x => new { x.CustomerId, x.YearMonth })
            .IsUnique();

        builder.Entity<ProductReview>()
            .HasIndex(x => new { x.ProductId, x.OrderId, x.CustomerId })
            .IsUnique();

        builder.Entity<CmsBlock>().HasIndex(x => x.Key).IsUnique();
        builder.Entity<PolicyDocument>().HasIndex(x => x.Slug).IsUnique();
        builder.Entity<PolicyVersion>()
            .HasIndex(x => new { x.PolicyDocumentId, x.VersionNumber })
            .IsUnique();

        builder.Entity<CommercializationConsent>()
            .HasIndex(x => x.CustomRequestId)
            .IsUnique();
    }
}
