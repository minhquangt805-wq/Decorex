namespace Decorex.Api.Domain.Enums;

public enum ProductAvailabilityStatus
{
    InStock,
    MadeToOrder,
    Unavailable,
    CustomDesign
}

public enum ProductKind
{
    Stocked,
    Backorderable,
    CustomTemplate
}

public enum DeliveryMode
{
    Combined,
    Split
}

public enum OrderStatus
{
    PendingPayment,
    Confirmed,
    InProgress,
    PartiallyShipped,
    Shipped,
    Delivered,
    Completed,
    Cancelled
}

public enum ObligationType
{
    FixedDeposit,
    MadeToOrderDeposit,
    FixedBalance,
    PendingEstimateShipping,
    ShippingAdjustment,
    CodBalance
}

public enum ObligationStatus
{
    Pending,
    AwaitingCustomerApproval,
    PartiallyPaid,
    Paid,
    Expired,
    Cancelled
}

public enum PaymentTransactionStatus
{
    Pending,
    Verified,
    Unmatched,
    Failed
}

public enum CarrierMode
{
    Ghn,
    ManualAlternate
}

public enum ShipmentStatus
{
    PendingDispatch,
    Dispatched,
    InTransit,
    Delivered,
    DeliveryFailed,
    Returned
}

public enum CodStatus
{
    NotApplicable,
    PendingCollection,
    CollectedPendingRemittance,
    Remitted
}

public enum CustomRequestStatus
{
    Submitted,
    InDiscussion,
    DesignProposed,
    DesignApproved,
    Quoted,
    QuoteAccepted,
    InProduction,
    ProofSubmitted,
    ProofApproved,
    ConvertedToOrder,
    Cancelled
}

public enum AfterSalesType
{
    Cancellation,
    Return,
    Exchange,
    Complaint,
    DeliveryDispute,
    DeadlineDelay
}

public enum AfterSalesStatus
{
    Open,
    UnderReview,
    Approved,
    Rejected,
    InspectionPending,
    Resolved
}

public enum RefundStatus
{
    PendingApproval,
    Approved,
    Executed,
    Reconciled,
    Rejected,
    Failed,
    Unknown
}

public enum PolicyAuthorityScope
{
    SellerCommercial,
    SharedSitePolicy,
    OwnerLegal
}

public enum VoucherDiscountType
{
    FixedVnd,
    Percentage
}

public enum MediaAccessScope
{
    PublicCatalog,
    PublicAvatar,
    PrivateCustomRequest,
    PrivateSupportChat,
    PrivateAfterSales,
    PrivateShipmentProof,
    PublicReview
}

public enum ItemPreparationStatus
{
    Pending,
    InProgress,
    ReadyToShip
}

public enum DepositCalculationMode
{
    Percentage,
    FixedPerUnit
}

public enum DispatchIntentState
{
    None = 0,
    PendingExternal = 1,
    Confirmed = 2,
    UnknownExternal = 3
}

public enum OutboxStatus
{
    Pending = 0,
    Claimed = 1,
    Dispatched = 2,
    AmbiguousExternal = 3,
    DeadLettered = 4,
    Suppressed = 5
}

public enum VoucherGroup
{
    ProductPromotion,
    AccountBenefit,
    Shipping
}

public enum InventoryMovementType
{
    InitialStock,
    Reserve,
    Release,
    Commit,
    Dispatch,
    Restock,
    Adjust
}

public enum SupportThreadStatus
{
    Open,
    Resolved
}

public enum AmendmentProposalStatus
{
    PendingCustomerApproval,
    Accepted,
    Rejected,
    Expired
}

public enum FeeResponsibility
{
    SellerFault,
    CustomerVoluntary
}

public enum LeaderboardPeriodType
{
    Weekly,
    Monthly
}
