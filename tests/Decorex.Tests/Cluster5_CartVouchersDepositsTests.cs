using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Xunit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Cluster5_CartVouchersDepositsTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Cluster5_CartVouchersDepositsTests(DecorexApiFactory factory)
    {
        _factory = factory;
        _guest = factory.CreateClient();
    }

    private async Task<HttpClient> LoginAsAsync(string email)
    {
        var resp = await _guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword, false));
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task Cluster5_SelectedCartLines_IsolatedBuyNow_And_OrderIdempotency()
    {
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var prod = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var v1 = prod!.Variants[0].Id;
        var v2 = prod.Variants[1].Id;

        // Clear any pre-existing cart items
        var initCart = await customer1.GetFromJsonAsync<CartDto>("/api/v1/cart", JsonOpts);
        foreach (var item in initCart!.Items)
        {
            await customer1.DeleteAsync($"/api/v1/cart/items/{item.ItemId}");
        }

        // Add 2 variants to cart
        (await customer1.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(v1, 1))).EnsureSuccessStatusCode();
        var cartWith2 = await (await customer1.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(v2, 1)))
            .Content.ReadFromJsonAsync<CartDto>(JsonOpts);
        Assert.Equal(2, cartWith2!.Items.Count);

        // 1. Isolated Buy-Now does NOT clear or touch Cart!
        var buyNowResp = await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses![0].Id, BuyNowItem: new BuyNowItemInput(v1, 1)));
        Assert.Equal(HttpStatusCode.Created, buyNowResp.StatusCode);
        var cartAfterBuyNow = await customer1.GetFromJsonAsync<CartDto>("/api/v1/cart", JsonOpts);
        Assert.Equal(2, cartAfterBuyNow!.Items.Count);

        // 2. Selected Cart Line checkout + IdempotencyKey removes ONLY selected item and preserves unselected item
        var selectedLineId = cartAfterBuyNow.Items.First(i => i.VariantId == v1).ItemId;
        var idemKey = $"idem-{Guid.NewGuid():N}";
        var o1 = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses[0].Id, SelectedCartItemIds: new List<Guid> { selectedLineId }, IdempotencyKey: idemKey)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        var o2 = await (await customer1.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses[0].Id, SelectedCartItemIds: new List<Guid> { selectedLineId }, IdempotencyKey: idemKey)))
            .Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts);
        Assert.Equal(o1!.Id, o2!.Id);

        var cartAfterSelected = await customer1.GetFromJsonAsync<CartDto>("/api/v1/cart", JsonOpts);
        Assert.Single(cartAfterSelected!.Items);
        Assert.Equal(v2, cartAfterSelected.Items[0].VariantId);

        // Clean up remaining cart item
        await customer1.DeleteAsync($"/api/v1/cart/items/{cartAfterSelected.Items[0].ItemId}");
    }

    [Fact]
    public async Task CheckoutRejectsStaleSelectionAndUnpublishedCartItemAtomically()
    {
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var addresses = await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var product = await _guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = product!.Variants[0].Id;
        var cart = await (await customer.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(variant, 1)))
            .Content.ReadFromJsonAsync<CartDto>(JsonOpts);
        var itemId = cart!.Items.First(i => i.VariantId == variant).ItemId;
        int before;
        using (var scope = _factory.Services.CreateScope())
            before = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Orders.CountAsync();
        var wrongSelection = await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses![0].Id, SelectedCartItemIds: [itemId, Guid.NewGuid()]));
        Assert.Equal(HttpStatusCode.Conflict, wrongSelection.StatusCode);
        Assert.Contains("SELECTED_CART_ITEMS_NOT_FOUND", await wrongSelection.Content.ReadAsStringAsync());

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var v = await db.ProductVariants.Include(v => v.Product).SingleAsync(v => v.Id == variant);
            v.Product.IsPublished = false; // Seller unpublishes after customer added the item.
            await db.SaveChangesAsync();
        }
        var hidden = await customer.PostAsJsonAsync("/api/v1/orders",
            new PlaceOrderRequest(addresses[0].Id, SelectedCartItemIds: [itemId]));
        Assert.Equal(HttpStatusCode.Conflict, hidden.StatusCode);
        Assert.Contains("PRODUCT_NOT_AVAILABLE_FOR_SALE", await hidden.Content.ReadAsStringAsync());
        using var verify = _factory.Services.CreateScope();
        var ctx = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(before, await ctx.Orders.CountAsync());
        Assert.True(await ctx.CartItems.AnyAsync(c => c.Id == itemId));
    }

    [Fact]
    public async Task Cluster5_MultiGroupVoucherMatrix_BestComboOptimizer_PrivateWallet_And_VariantFixedDeposit()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);
        var c1Profile = await customer1.GetFromJsonAsync<UserProfileDto>("/api/v1/auth/me", JsonOpts);
        var c1Addresses = await customer1.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var c2Addresses = await customer2.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);

        // Create a variant with FixedPerUnit deposit override (100k/unit)
        var cats = await _guest.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", JsonOpts);
        var slug = $"dep-override-{Guid.NewGuid():N}"[..26];
        var prod = await (await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            slug, "Gối Len Thủ Công", "Handmade Wool Pillow", "Mô tả", "Desc",
            cats![0].Id, null, ProductKind.Stocked, IsPublished: true,
            new List<CreateProductVariantRequest>
            {
                new($"DEP-{Guid.NewGuid():N}"[..12], "Size L", "Size L", 400_000, 10, false, 0, 3, null,
                    DepositModeOverride: DepositCalculationMode.FixedPerUnit, DepositFixedVndOverride: 100_000)
            }))).Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        var variantId = prod!.Variants[0].Id;

        // 1. Variant FixedPerUnit deposit override vs full online pay
        var codPreview = await (await customer1.PostAsJsonAsync("/api/v1/checkout/preview",
            new CheckoutPreviewRequest(c1Addresses![0].Id, PreferCodForRemainingBalance: true, BuyNowItem: new BuyNowItemInput(variantId, 1))))
            .Content.ReadFromJsonAsync<CheckoutPreviewResponse>(JsonOpts);
        Assert.Equal(100_000, codPreview!.ImmediateOnlinePaymentVnd);
        Assert.Equal(codPreview.TotalAmountVnd - 100_000, codPreview.CodBalanceVnd);

        var fullOnlinePreview = await (await customer1.PostAsJsonAsync("/api/v1/checkout/preview",
            new CheckoutPreviewRequest(c1Addresses[0].Id, PreferCodForRemainingBalance: false, BuyNowItem: new BuyNowItemInput(variantId, 1))))
            .Content.ReadFromJsonAsync<CheckoutPreviewResponse>(JsonOpts);
        Assert.Equal(fullOnlinePreview!.TotalAmountVnd, fullOnlinePreview.ImmediateOnlinePaymentVnd);
        Assert.Equal(0, fullOnlinePreview.CodBalanceVnd);

        // 2. Create 3-group vouchers + bilateral incompatibility + private customer1 voucher
        var suffix = Guid.NewGuid().ToString("N")[..4].ToUpperInvariant();
        var prodCode = $"PR50{suffix}";
        var acctCode = $"AC30{suffix}";
        var shipCode = $"SH20{suffix}";
        var exclCode = $"EX10{suffix}";

        (await seller.PostAsJsonAsync("/api/v1/vouchers", new CreateVoucherRequest(
            prodCode, "Giảm SP 50k", "50k off", VoucherDiscountType.FixedVnd, 50_000, null, 200_000, 100, null,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), Group: VoucherGroup.ProductPromotion))).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync("/api/v1/vouchers", new CreateVoucherRequest(
            acctCode, "Quà riêng 30k", "Private 30k", VoucherDiscountType.FixedVnd, 30_000, null, 200_000, 10, null,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), Group: VoucherGroup.AccountBenefit,
            IsPrivate: true, AssignedCustomerId: c1Profile!.Id))).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync("/api/v1/vouchers", new CreateVoucherRequest(
            shipCode, "Freeship 20k", "Ship 20k", VoucherDiscountType.FixedVnd, 20_000, null, 100_000, 100, null,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), Group: VoucherGroup.Shipping))).EnsureSuccessStatusCode();
        (await seller.PostAsJsonAsync("/api/v1/vouchers", new CreateVoucherRequest(
            exclCode, "Không gộp SP", "Excl prod", VoucherDiscountType.FixedVnd, 10_000, null, 100_000, 100, null,
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30), Group: VoucherGroup.AccountBenefit,
            IncompatibleWithGroupsCsv: "ProductPromotion"))).EnsureSuccessStatusCode();

        // Private voucher isolation: hidden from public list & Customer2 gets 403
        var pubVouchers = await _guest.GetFromJsonAsync<List<VoucherDto>>("/api/v1/vouchers", JsonOpts);
        Assert.DoesNotContain(pubVouchers!, v => v.Code == acctCode);
        var c1Wallet = await customer1.GetFromJsonAsync<List<VoucherDto>>("/api/v1/vouchers/my-wallet", JsonOpts);
        Assert.Contains(c1Wallet!, v => v.Code == acctCode);

        var c2UsePrivate = await customer2.PostAsJsonAsync("/api/v1/checkout/preview",
            new CheckoutPreviewRequest(c2Addresses![0].Id, VoucherCode: acctCode, BuyNowItem: new BuyNowItemInput(variantId, 1)));
        Assert.Equal(HttpStatusCode.Forbidden, c2UsePrivate.StatusCode);

        // Bilateral incompatibility & duplicate group rejected (400)
        var incompatible = await customer1.PostAsJsonAsync("/api/v1/checkout/preview",
            new CheckoutPreviewRequest(c1Addresses[0].Id, VoucherCodes: new List<string> { prodCode, exclCode }, BuyNowItem: new BuyNowItemInput(variantId, 1)));
        Assert.Equal(HttpStatusCode.BadRequest, incompatible.StatusCode);
        Assert.Contains("VOUCHER_INCOMPATIBLE", await incompatible.Content.ReadAsStringAsync());

        var dupGroup = await customer1.PostAsJsonAsync("/api/v1/checkout/preview",
            new CheckoutPreviewRequest(c1Addresses[0].Id, VoucherCodes: new List<string> { acctCode, exclCode }, BuyNowItem: new BuyNowItemInput(variantId, 1)));
        Assert.Equal(HttpStatusCode.BadRequest, dupGroup.StatusCode);
        Assert.Contains("VOUCHER_GROUP_CONFLICT", await dupGroup.Content.ReadAsStringAsync());

        // Best-combo optimizer suggests compatible 3-group combo (ProductPromotion + AccountBenefit + Shipping)
        var suggested = await (await customer1.PostAsJsonAsync("/api/v1/checkout/suggest-vouchers",
            new CheckoutPreviewRequest(c1Addresses[0].Id, BuyNowItem: new BuyNowItemInput(variantId, 1))))
            .Content.ReadFromJsonAsync<SuggestedVoucherComboDto>(JsonOpts);
        Assert.Contains(prodCode, suggested!.SuggestedVoucherCodes);
        Assert.Contains(acctCode, suggested.SuggestedVoucherCodes);
        Assert.Contains(shipCode, suggested.SuggestedVoucherCodes);
        Assert.True(suggested.TotalSavingsVnd >= 100_000);
    }
}
