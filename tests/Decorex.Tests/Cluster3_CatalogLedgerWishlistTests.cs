using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Xunit;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class Cluster3_CatalogLedgerWishlistTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public Cluster3_CatalogLedgerWishlistTests(DecorexApiFactory factory)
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
    public async Task Cluster3_SameVariantFilter_AccentInsensitiveSearch_Facets_Gallery_And_Tags()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);

        // 1. Accent-insensitive search finds "Bó Hoa Hướng Dương Len Móc" using "huong duong"
        var accentSearch = await _guest.GetFromJsonAsync<PagedResult<ProductSummaryDto>>("/api/v1/catalog/products?search=huong%20duong", JsonOpts);
        Assert.Contains(accentSearch!.Items, p => p.Slug == "sunflower-crochet-bouquet");

        // 2. Create a 2-variant product to prove SAME-VARIANT filtering (C03 / G13)
        var cats = await _guest.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", JsonOpts);
        var occs = await _guest.GetFromJsonAsync<List<OccasionDto>>("/api/v1/catalog/occasions", JsonOpts);
        var recs = await _guest.GetFromJsonAsync<List<RecipientGroupDto>>("/api/v1/catalog/recipients", JsonOpts);
        Assert.NotEmpty(recs!);

        var slug = $"same-variant-test-{Guid.NewGuid():N}"[..32];
        var createResp = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            slug, "Khăn Len Đa Biến Thể", "Multi-Variant Wool Scarf",
            "Mô tả tiếng Việt", "English description",
            cats![0].Id, occs![0].Id, ProductKind.Stocked, IsPublished: true,
            new List<CreateProductVariantRequest>
            {
                new($"SV-PK-S-{Guid.NewGuid():N}"[..16], "Hồng S", "Pink S", 200_000, 0, false, 0, 3, null,
                    ColorCode: "pink", ColorNameVi: "Hồng", ColorNameEn: "Pink", SizeCode: "S", SizeNameVi: "Nhỏ", SizeNameEn: "Small"),
                new($"SV-BL-L-{Guid.NewGuid():N}"[..16], "Xanh L", "Blue L", 500_000, 5, false, 0, 3, null,
                    ColorCode: "blue", ColorNameVi: "Xanh", ColorNameEn: "Blue", SizeCode: "L", SizeNameVi: "Lớn", SizeNameEn: "Large")
            },
            OccasionIds: occs.Take(2).Select(o => o.Id).ToList(),
            RecipientGroupIds: recs!.Take(2).Select(r => r.Id).ToList()));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);

        // Cross-variant combination MUST NOT match (pink is S/Unavailable; blue is L/InStock)
        var crossColorSize = await _guest.GetFromJsonAsync<PagedResult<ProductSummaryDto>>(
            $"/api/v1/catalog/products?search={slug}&colors=pink&sizes=L", JsonOpts);
        Assert.Empty(crossColorSize!.Items);

        var crossColorAvail = await _guest.GetFromJsonAsync<PagedResult<ProductSummaryDto>>(
            $"/api/v1/catalog/products?search={slug}&colors=pink&availability=InStock", JsonOpts);
        Assert.Empty(crossColorAvail!.Items);

        // Same-variant match (blue + L + price 450k..550k + InStock) MUST match
        var exactVariant = await _guest.GetFromJsonAsync<PagedResult<ProductSummaryDto>>(
            $"/api/v1/catalog/products?search={slug}&colors=pink,blue&sizes=L&minPriceVnd=450000&maxPriceVnd=550000&availability=InStock", JsonOpts);
        Assert.Single(exactVariant!.Items);
        Assert.Equal(slug, exactVariant.Items[0].Slug);

        // 3. Gallery update sets cover image and order
        var galleryResp = await seller.PutAsJsonAsync($"/api/v1/catalog/products/{created!.Id}/gallery",
            new UpdateProductGalleryRequest(new List<ProductImageInput>
            {
                new(null, "/media/public/scarf-1.webp", "Ảnh 1", "Photo 1", 0, IsCover: false),
                new(null, "/media/public/scarf-cover.webp", "Ảnh bìa", "Cover photo", 1, IsCover: true)
            }));
        galleryResp.EnsureSuccessStatusCode();
        var afterGallery = await galleryResp.Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        Assert.Equal("/media/public/scarf-cover.webp", afterGallery!.PrimaryImageUrl);
        Assert.Equal(2, afterGallery.Images!.Count);

        // 4. Facets endpoint returns colors, sizes, recipients, occasions, categories, price bounds
        var facets = await _guest.GetFromJsonAsync<CatalogFacetsDto>("/api/v1/catalog/facets", JsonOpts);
        Assert.NotNull(facets);
        Assert.Contains(facets!.Colors, c => c.Code == "blue");
        Assert.Contains(facets.Sizes, s => s.Code == "L");
        Assert.NotEmpty(facets.Recipients);
        Assert.True(facets.MaxPriceVnd >= 500_000);
    }


    [Fact]
    public async Task ShowroomStock_SeparatesPhysicalStockFromFulfillment_WithSameVariantFiltersAndPaging()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var categories = await _guest.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", JsonOpts);
        var prefix = $"showroom-fixture-{Guid.NewGuid():N}";
        CreateProductVariantRequest Variant(string color, string size, long price, int onHand, bool backorder = false)
            => new($"SHOW-{Guid.NewGuid():N}", color, color, price, onHand, backorder, backorder ? 4 : 0, 3, null, ColorCode: color, SizeCode: size);
        async Task<ProductDetailDto> Create(string name, ProductKind kind, params CreateProductVariantRequest[] variants)
        {
            var response = await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
                $"{prefix}-{name}", name, name, "Mô tả", "Description", categories![0].Id, null, kind, true, variants.ToList()));
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts))!;
        }
        var mixed = await Create("mixed", ProductKind.Backorderable, Variant("pink", "S", 200_000, 0, true), Variant("blue", "L", 500_000, 5));
        var made = await Create("made", ProductKind.Backorderable, Variant("pink", "S", 300_000, 0, true), Variant("blue", "L", 350_000, 4));
        var unavailable = await Create("unavailable", ProductKind.Stocked, Variant("pink", "S", 400_000, 2));
        var custom = await Create("custom", ProductKind.CustomTemplate, Variant("pink", "S", 600_000, 3));
        var inactiveOnly = await Create("inactive", ProductKind.Stocked, Variant("pink", "S", 700_000, 5));
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var inactiveStockId = made.Variants.Single(v => v.ColorCode == "blue").Id;
            var inactiveStock = await db.ProductVariants.SingleAsync(v => v.Id == inactiveStockId);
            inactiveStock.IsActive = false;
            var fullyAllocatedId = unavailable.Variants[0].Id;
            var fullyAllocated = await db.ProductVariants.SingleAsync(v => v.Id == fullyAllocatedId);
            fullyAllocated.ReservedQty = 1; fullyAllocated.CommittedQty = 1;
            var inactiveOnlyId = inactiveOnly.Variants[0].Id;
            (await db.ProductVariants.SingleAsync(v => v.Id == inactiveOnlyId)).IsActive = false;
            await db.SaveChangesAsync();
        }
        async Task<PagedResult<ProductSummaryDto>> Search(string args) =>
            (await _guest.GetFromJsonAsync<PagedResult<ProductSummaryDto>>($"/api/v1/catalog/products?search={prefix}&{args}", JsonOpts))!;

        var all = await Search("showroomStock=all");
        Assert.Equal(3, all.TotalCount);
        Assert.Equal(new[] { made.Id, mixed.Id, unavailable.Id }.Order(), all.Items.Select(x => x.Id).Order());
        Assert.DoesNotContain(all.Items, p => p.Id == custom.Id || p.Id == inactiveOnly.Id);
        var stocked = await Search("showroomStock=InStock");
        Assert.Equal(mixed.Id, Assert.Single(stocked.Items).Id);
        Assert.Equal(ProductAvailabilityStatus.InStock, stocked.Items[0].AvailabilityStatus);
        Assert.Empty((await Search("showroomStock=inStock&colors=pink")).Items);
        Assert.Empty((await Search("showroomStock=inStock&colors=blue&sizes=S")).Items);
        Assert.Empty((await Search("showroomStock=inStock&colors=blue&maxPriceVnd=300000")).Items);
        Assert.Equal(mixed.Id, Assert.Single((await Search("showroomStock=inStock&colors=blue&sizes=L&minPriceVnd=450000&availability=InStock")).Items).Id);
        Assert.Empty((await Search("showroomStock=inStock&availability=MadeToOrder")).Items);

        var outOfStock = await Search("showroomStock=outOfStock&sortBy=price_asc");
        Assert.Equal(2, outOfStock.TotalCount);
        Assert.Equal(made.Id, outOfStock.Items[0].Id);
        Assert.Equal(ProductAvailabilityStatus.MadeToOrder, outOfStock.Items[0].AvailabilityStatus);
        Assert.Equal(unavailable.Id, outOfStock.Items[1].Id);
        Assert.Equal(ProductAvailabilityStatus.Unavailable, outOfStock.Items[1].AvailabilityStatus);
        Assert.DoesNotContain(outOfStock.Items, p => p.Id == mixed.Id);
        Assert.Empty((await Search("showroomStock=outOfStock&colors=blue")).Items);
        Assert.Equal(made.Id, Assert.Single((await Search("showroomStock=outOfStock&colors=pink&availability=MadeToOrder")).Items).Id);
        var page1 = await Search("showroomStock=outOfStock&sortBy=price_asc&pageSize=1&page=1");
        var page2 = await Search("showroomStock=outOfStock&sortBy=price_asc&pageSize=1&page=2");
        Assert.Equal(2, page1.TotalCount); Assert.Equal(2, page2.TotalCount);
        Assert.Equal(2, page1.TotalPages); Assert.Equal(made.Id, Assert.Single(page1.Items).Id);
        Assert.Equal(unavailable.Id, Assert.Single(page2.Items).Id);
        Assert.Empty((await Search("showroomStock=outOfStock&pageSize=1&page=3")).Items);

        // Legacy availability remains a per-variant filter, deliberately not a physical showroom classification.
        var legacy = await Search("availability=MadeToOrder&colors=pink");
        Assert.Equal(2, legacy.TotalCount);
        Assert.Contains(legacy.Items, p => p.Id == mixed.Id && p.AvailabilityStatus == ProductAvailabilityStatus.InStock);
        Assert.Equal(custom.Id, Assert.Single((await Search("availability=CustomDesign")).Items).Id);
        var invalid = await _guest.GetAsync($"/api/v1/catalog/products?search={prefix}&showroomStock=bogus");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains("INVALID_SHOWROOM_STOCK", await invalid.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cluster3_StockMovementLedger_WishlistRestockAlert_And_LargeQuantityRequest()
    {
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var customer = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);

        // Create an out-of-stock variant to test Wishlist restock notification + Stock Movement Ledger
        var cats = await _guest.GetFromJsonAsync<List<CategoryDto>>("/api/v1/catalog/categories", JsonOpts);
        var slug = $"restock-test-{Guid.NewGuid():N}"[..28];
        var prod = await (await seller.PostAsJsonAsync("/api/v1/catalog/products", new CreateProductRequest(
            slug, "Gấu Len Hiếm", "Rare Crochet Bear", "Mô tả", "Desc",
            cats![0].Id, null, ProductKind.Stocked, IsPublished: true,
            new List<CreateProductVariantRequest>
            {
                new($"RARE-{Guid.NewGuid():N}"[..14], "Nâu", "Brown", 300_000, 0, false, 0, 3, null)
            }))).Content.ReadFromJsonAsync<ProductDetailDto>(JsonOpts);
        var variantId = prod!.Variants[0].Id;

        // 1. Customer adds variant to wishlist (default InApp=true, Email=false)
        var wish = await (await customer.PostAsJsonAsync("/api/v1/wishlist", new UpsertWishlistItemRequest(variantId)))
            .Content.ReadFromJsonAsync<WishlistItemDto>(JsonOpts);
        Assert.True(wish!.NotifyInAppOnRestock);
        Assert.False(wish.NotifyEmailOnRestock);

        // 2. Seller restocks +4 -> append-only InventoryMovement logged + Restock notification created for Customer
        (await seller.PatchAsJsonAsync($"/api/v1/catalog/variants/{variantId}/inventory",
            new AdjustInventoryRequest(4, null, null, null, "Restocked handmade batch"))).EnsureSuccessStatusCode();

        var movements = await seller.GetFromJsonAsync<List<InventoryMovementDto>>($"/api/v1/catalog/variants/{variantId}/movements", JsonOpts);
        Assert.NotEmpty(movements!);
        Assert.Equal(InventoryMovementType.Restock, movements![0].MovementType);
        Assert.Equal(4, movements[0].OnHandAfter);

        var notifications = await customer.GetFromJsonAsync<List<NotificationDto>>("/api/v1/notifications", JsonOpts);
        Assert.Contains(notifications!, n => n.Category == "Restock" && n.ActionUrl == $"/products/{slug}?variant={variantId}");

        // 3. LargeQuantityRequest has ZERO stock side effects before Seller proposal + Customer acceptance
        var lqr = await (await customer.PostAsJsonAsync("/api/v1/catalog/large-quantity-requests",
            new CreateLargeQuantityRequest(variantId, 50, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(30)), "Corporate gift order")))
            .Content.ReadFromJsonAsync<LargeQuantityRequestDto>(JsonOpts);
        Assert.Equal("Pending", lqr!.Status);

        var prodCheck = await _guest.GetFromJsonAsync<ProductDetailDto>($"/api/v1/catalog/products/{slug}", JsonOpts);
        Assert.Equal(4, prodCheck!.Variants[0].AvailableStock); // Still 4! Zero side effects!

        var proposed = await (await seller.PostAsJsonAsync($"/api/v1/catalog/large-quantity-requests/{lqr.Id}/propose",
            new ProposeLargeQuantityRequest(270_000, 4_000_000, 21, "Bulk discount applied")))
            .Content.ReadFromJsonAsync<LargeQuantityRequestDto>(JsonOpts);
        Assert.Equal("Proposed", proposed!.Status);
        Assert.Equal(270_000, proposed.ProposedUnitPriceVnd);

        var revisedResponse = await seller.PostAsJsonAsync($"/api/v1/catalog/large-quantity-requests/{lqr.Id}/propose",
            new ProposeLargeQuantityRequest(260_000, 4_000_000, 21, "Revised offer"));
        revisedResponse.EnsureSuccessStatusCode();
        var revised = (await revisedResponse.Content.ReadFromJsonAsync<LargeQuantityRequestDto>(JsonOpts))!;
        Assert.Equal(proposed.ProposalVersion + 1, revised.ProposalVersion);
        var stale = await customer.PostAsJsonAsync($"/api/v1/catalog/large-quantity-requests/{lqr.Id}/respond", new RespondLargeQuantityRequest(true, proposed.ProposalVersion));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains("STALE_LARGE_QUANTITY_PROPOSAL", await stale.Content.ReadAsStringAsync());
        var accepted = await (await customer.PostAsJsonAsync($"/api/v1/catalog/large-quantity-requests/{lqr.Id}/respond",
            new RespondLargeQuantityRequest(true, revised.ProposalVersion)))
            .Content.ReadFromJsonAsync<LargeQuantityRequestDto>(JsonOpts);
        Assert.Equal("Accepted", accepted!.Status);
        var history = (await customer.GetFromJsonAsync<List<LargeQuantityProposalDto>>($"/api/v1/catalog/large-quantity-requests/{lqr.Id}/proposals", JsonOpts))!;
        Assert.Equal(2, history.Count);
        Assert.Equal("Accepted", history.Single(p => p.Version == revised.ProposalVersion).Status);
        Assert.Equal("Superseded", history.Single(p => p.Version == proposed.ProposalVersion).Status);
        var address = (await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts))!.First();
        var bulkRequest = new PlaceOrderRequest(address.Id, AcceptedLargeQuantityRequestId: lqr.Id, ExpectedLargeQuantityProposalVersion: revised.ProposalVersion);
        var insufficient = await customer.PostAsJsonAsync("/api/v1/orders", bulkRequest);
        Assert.Equal(HttpStatusCode.Conflict, insufficient.StatusCode);
        Assert.Contains("INSUFFICIENT_CAPACITY", await insufficient.Content.ReadAsStringAsync());
        (await seller.PatchAsJsonAsync($"/api/v1/catalog/variants/{variantId}/inventory", new AdjustInventoryRequest(46, null, null, null, "Capacity confirmed for bulk order"))).EnsureSuccessStatusCode();
        var placed = await customer.PostAsJsonAsync("/api/v1/orders", bulkRequest);
        placed.EnsureSuccessStatusCode();
        var bulkOrder = (await placed.Content.ReadFromJsonAsync<OrderDetailDto>(JsonOpts))!;
        Assert.Equal(lqr.Id, bulkOrder.LargeQuantityRequestId);
        Assert.Equal(revised.ProposalVersion, bulkOrder.LargeQuantityProposalVersion);
        Assert.Equal(21, bulkOrder.AgreedBulkLeadTimeDays);
        Assert.Equal(50 * 260_000L, bulkOrder.SubtotalVnd);
        Assert.Equal(260_000L, Assert.Single(bulkOrder.Items).UnitPriceVnd);
        Assert.Equal(HttpStatusCode.Conflict, (await customer.PostAsJsonAsync("/api/v1/orders", bulkRequest)).StatusCode);

        // Clean up wishlist item
        (await customer.DeleteAsync($"/api/v1/wishlist/{variantId}")).EnsureSuccessStatusCode();
    }
}
