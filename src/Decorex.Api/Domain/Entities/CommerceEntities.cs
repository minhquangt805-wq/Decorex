using Decorex.Api.Domain.Enums;

namespace Decorex.Api.Domain.Entities;

public class Cart
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CustomerId { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<CartItem> Items { get; set; } = new();
}

public class CartItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CartId { get; set; }
    public Guid VariantId { get; set; }
    public ProductVariant Variant { get; set; } = null!;
    public int Quantity { get; set; }
}

public class Order
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string OrderNumber { get; set; } = string.Empty;
    public string CustomerId { get; set; } = string.Empty;
    public OrderStatus Status { get; set; } = OrderStatus.PendingPayment;
    public DeliveryMode DeliveryMode { get; set; } = DeliveryMode.Combined;
    public bool HasCustomItems { get; set; }
    public bool HasBackorderItems { get; set; }

    // Immutable address snapshot
    public string RecipientName { get; set; } = string.Empty;
    public string RecipientPhone { get; set; } = string.Empty;
    public string ProvinceCode { get; set; } = string.Empty;
    public string ProvinceNameSnapshot { get; set; } = string.Empty;
    public string WardCode { get; set; } = string.Empty;
    public string WardNameSnapshot { get; set; } = string.Empty;
    public string StreetLineSnapshot { get; set; } = string.Empty;

    // Integer VND financial totals
    public long SubtotalVnd { get; set; }
    public long VoucherDiscountVnd { get; set; }
    public string? AppliedVoucherCode { get; set; }
    public long AgreedShippingFeeVnd { get; set; }
    public long TotalAmountVnd { get; set; }
    public long PaidAmountVnd { get; set; }
    public long RefundedAmountVnd { get; set; }

    // Policy snapshot at checkout
    public string PolicySnapshotJson { get; set; } = "{}";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public List<OrderItem> Items { get; set; } = new();
    public List<PaymentObligation> Obligations { get; set; } = new();
    public List<Shipment> Shipments { get; set; } = new();
}

public class OrderItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public Guid? VariantId { get; set; }
    public Guid? CustomRequestId { get; set; }
    public string SkuSnapshot { get; set; } = string.Empty;
    public string ProductNameSnapshot { get; set; } = string.Empty;
    public bool IsBackorder { get; set; }
    public bool IsCustom { get; set; }
    public int Quantity { get; set; }
    public long UnitPriceVnd { get; set; }
    public long AllocatedDiscountVnd { get; set; }
    public long NetLineTotalVnd { get; set; }
    public ItemPreparationStatus PreparationStatus { get; set; } = ItemPreparationStatus.Pending;
}

public class PaymentObligation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public ObligationType Type { get; set; }
    public ObligationStatus Status { get; set; } = ObligationStatus.Pending;
    public int RevisionNumber { get; set; } = 1;
    public long AmountVnd { get; set; }
    public long PaidAmountVnd { get; set; }
    public bool IsEstimateOnly { get; set; }
    public string PaymentReference { get; set; } = string.Empty;
    public string? QrCodePayload { get; set; }
    public DateTimeOffset? ExpiresAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class PaymentTransaction
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? OrderId { get; set; }
    public string ProviderName { get; set; } = "LocalSimulation";
    public string ProviderTransactionId { get; set; } = string.Empty;
    public string PaymentReference { get; set; } = string.Empty;
    public long AmountVnd { get; set; }
    public PaymentTransactionStatus Status { get; set; } = PaymentTransactionStatus.Verified;
    public bool IsSimulated { get; set; }
    public string RawPayloadJson { get; set; } = "{}";
    public DateTimeOffset ReceivedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class PaymentAllocation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PaymentTransactionId { get; set; }
    public Guid PaymentObligationId { get; set; }
    public long AllocatedAmountVnd { get; set; }
    public DateTimeOffset AllocatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class WebhookEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ProviderName { get; set; } = string.Empty;
    public string ExternalEventId { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = "{}";
    public bool Processed { get; set; }
    public DateTimeOffset ReceivedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class Shipment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public string ShipmentGroupLabel { get; set; } = "Primary";
    public CarrierMode CarrierMode { get; set; } = CarrierMode.Ghn;
    public string CarrierName { get; set; } = "GHN";
    public string? TrackingCode { get; set; }
    public ShipmentStatus Status { get; set; } = ShipmentStatus.PendingDispatch;
    public long AgreedCustomerFeeVnd { get; set; }
    public long? ActualCarrierFeeVnd { get; set; }
    public long SellerVarianceVnd { get; set; }
    public long CodExpectedVnd { get; set; }
    public CodStatus CodStatus { get; set; } = CodStatus.NotApplicable;
    public bool CustomerConfirmedReceipt { get; set; }
    public DateTimeOffset? DispatchedAtUtc { get; set; }
    public DateTimeOffset? DeliveredAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<ShipmentEvent> Events { get; set; } = new();
}

public class ShipmentEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ShipmentId { get; set; }
    public string StatusCode { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public DateTimeOffset OccurredAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CodCollection
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ShipmentId { get; set; }
    public long CollectedAmountVnd { get; set; }
    public string EvidenceReference { get; set; } = string.Empty;
    public DateTimeOffset CollectedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class CodRemittance
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ShipmentId { get; set; }
    public long RemittedAmountVnd { get; set; }
    public string BankReference { get; set; } = string.Empty;
    public DateTimeOffset RemittedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class AfterSalesCase
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public string OpenedByUserId { get; set; } = string.Empty;
    public AfterSalesType Type { get; set; }
    public AfterSalesStatus Status { get; set; } = AfterSalesStatus.Open;
    public string Reason { get; set; } = string.Empty;
    public bool InspectionPassed { get; set; }
    public bool StockRestored { get; set; }
    public DateOnly? ProposedNewDeadline { get; set; }
    public bool? CustomerAcceptedDelay { get; set; }
    public string? ResolutionNotes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public class RefundRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OrderId { get; set; }
    public Guid? AfterSalesCaseId { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public long AmountVnd { get; set; }
    public RefundStatus Status { get; set; } = RefundStatus.PendingApproval;
    public string ExecutionMode { get; set; } = "Manual";
    public string? ExternalReference { get; set; }
    public string ApprovedByUserId { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExecutedAtUtc { get; set; }
}
