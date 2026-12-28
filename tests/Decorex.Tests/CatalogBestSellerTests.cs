using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class CatalogBestSellerTests(DecorexApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter() } };
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task NoDeliveredSales_NoInventedBestSellerRanks()
    {
        using var guest = factory.CreateClient();
        Assert.Empty((await guest.GetFromJsonAsync<List<BestSellerDto>>("/api/v1/catalog/best-sellers", JsonOpts))!);
    }

    [Fact]
    public async Task RankRetainedDeliveredUnitsAcrossVariants_NoPrivateCatalogOrSimulatedSales_StableTie()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var customerId = await db.Users.Where(u => u.Email == DevelopmentDataSeeder.Customer1Email).Select(u => u.Id).SingleAsync();
            var categoryId = await db.Categories.Select(c => c.Id).FirstAsync();
            Product Make(int suffix, bool published = true, bool discontinued = false, bool active = true, ProductKind kind = ProductKind.Stocked)
            {
                var id = Guid.Parse($"00000000-0000-0000-0001-{suffix:D12}");
                return new Product { Id = id, Slug = $"best-seller-{suffix}", NameVi = $"Món quà {suffix}", NameEn = $"Gift {suffix}", CategoryId = categoryId,
                    Kind = kind, IsPublished = published, IsDiscontinued = discontinued,
                    Variants = new List<ProductVariant> { new() { Sku = $"BEST-{suffix}-A", NameVi = "V", NameEn = "V", PriceVnd = 25_000, IsActive = active, OnHandQty = 5 },
                        new() { Sku = $"BEST-{suffix}-B", NameVi = "V", NameEn = "V", PriceVnd = 30_000, IsActive = active, OnHandQty = 5 } } };
            }
            var first = Make(1); var second = Make(2); var third = Make(3); var fourth = Make(4); var hidden = Make(5, published: false);
            var discontinued = Make(6, discontinued: true); var inactive = Make(7, active: false); var custom = Make(8, kind: ProductKind.CustomTemplate);
            var unsold = Make(9); var fullyReturned = Make(10); var simulated = Make(11);
            db.Products.AddRange(first, second, third, fourth, hidden, discontinued, inactive, custom, unsold, fullyReturned, simulated);
            await db.SaveChangesAsync();
            int orderNo = 0;
            Order AddOrder(Product p, int qty, OrderStatus status = OrderStatus.Delivered, int variantIndex = 0, bool isCustom = false)
            {
                var order = new Order { CustomerId = customerId, OrderNumber = $"BEST-TEST-{++orderNo}", Status = status, RecipientName = "Private recipient", RecipientPhone = "0900000000", ProvinceCode = "79", WardCode = "26734", StreetLineSnapshot = "Private address", TotalAmountVnd = 25_000L*qty, PaidAmountVnd = 25_000L*qty };
                order.Items.Add(new OrderItem { VariantId = p.Variants[variantIndex].Id, Quantity = qty, IsCustom = isCustom, SkuSnapshot = p.Variants[variantIndex].Sku, ProductNameSnapshot = p.NameVi, UnitPriceVnd = 25_000, NetLineTotalVnd = 25_000L*qty });
                db.Orders.Add(order); return order;
            }
            AfterSalesCase AddCase(Order order, int qty, AfterSalesType type, AfterSalesStatus status, bool received = false, bool restored = false)
            {
                var c = new AfterSalesCase { OrderId = order.Id, OrderItemId = order.Items[0].Id, OpenedByUserId = customerId, AffectedQty = qty, Type = type, Status = status,
                    InspectionPassed = received, ReturnReceivedAtUtc = received ? DateTimeOffset.UtcNow : null, StockRestored = restored, Reason = "Test only" };
                db.AfterSalesCases.Add(c); return c;
            }
            // 10+4 ordinary delivered units, minus 2 restored, 1 exchange, 1 settled but non-restock return = 10.
            var firstOrder = AddOrder(first, 10, OrderStatus.Completed);
            AddOrder(first, 4, variantIndex: 1);
            AddCase(firstOrder, 2, AfterSalesType.Return, AfterSalesStatus.Approved, received: true, restored: true);
            AddCase(firstOrder, 1, AfterSalesType.Exchange, AfterSalesStatus.Resolved, received: true);
            var refunded = AddCase(firstOrder, 1, AfterSalesType.Return, AfterSalesStatus.Resolved);
            db.RefundRecords.Add(new RefundRecord { OrderId = firstOrder.Id, AfterSalesCaseId = refunded.Id, Status = RefundStatus.Executed, AmountVnd = 25_000, IdempotencyKey = "best-test-return" });
            AddCase(firstOrder, 3, AfterSalesType.Return, AfterSalesStatus.Open); // Requested, not actually returned.
            AddCase(firstOrder, 2, AfterSalesType.Return, AfterSalesStatus.Rejected);
            AddCase(firstOrder, 9, AfterSalesType.Complaint, AfterSalesStatus.Resolved, received: true); // Not a return.
            AddOrder(second, 8); AddOrder(third, 8); AddOrder(fourth, 4);
            AddOrder(hidden, 150); AddOrder(discontinued, 150); AddOrder(inactive, 150); AddOrder(custom, 150);
            AddOrder(unsold, 150, OrderStatus.PendingPayment); AddOrder(unsold, 150, OrderStatus.Cancelled);
            AddOrder(unsold, 150, OrderStatus.Shipped); AddOrder(unsold, 150, isCustom: true);
            AddCase(AddOrder(fullyReturned, 200), 200, AfterSalesType.Return, AfterSalesStatus.Resolved, received: true, restored: true);
            var simulatedOrder = AddOrder(simulated, 300);
            db.PaymentTransactions.Add(new PaymentTransaction { OrderId = simulatedOrder.Id, IsSimulated = true, Status = PaymentTransactionStatus.Verified, ProviderTransactionId = "best-test-sim", ProviderName = "LocalSimulation", AmountVnd = 100_000 });
            // Simulated receipts with no order reference, but allocated to an order obligation, are excluded too.
            var allocationOrder = AddOrder(unsold, 400);
            var obligation = new PaymentObligation { OrderId = allocationOrder.Id, AmountVnd = 100_000, PaymentReference = "BEST-ALLOC" };
            var transaction = new PaymentTransaction { IsSimulated = true, Status = PaymentTransactionStatus.Verified, ProviderTransactionId = "best-test-sim-alloc", ProviderName = "LocalSimulation", AmountVnd = 100_000 };
            db.PaymentObligations.Add(obligation); db.PaymentTransactions.Add(transaction);
            db.PaymentAllocations.Add(new PaymentAllocation { PaymentObligationId = obligation.Id, PaymentTransactionId = transaction.Id, AllocatedAmountVnd = 100_000 });
            await db.SaveChangesAsync();
        }
        using var client = factory.CreateClient();
        var json = await client.GetStringAsync("/api/v1/catalog/best-sellers");
        Assert.DoesNotContain("Private recipient", json);
        Assert.DoesNotContain("Private address", json);
        var items = JsonSerializer.Deserialize<List<BestSellerDto>>(json, JsonOpts)!;
        Assert.Equal(new[] {1, 2, 3}, items.Select(x => x.Rank));
        Assert.Equal(new long[] {10, 8, 8}, items.Select(x => x.SoldQuantity));
        Assert.Equal(new[] {"best-seller-1", "best-seller-2", "best-seller-3"}, items.Select(x => x.Product.Slug));
        Assert.All(items, x => { Assert.True(x.Product.IsPublished); Assert.Equal(25_000, x.Product.MinPriceVnd); });
    }
}
