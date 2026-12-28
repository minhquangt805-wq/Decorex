using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class PausedStoreCartSafetyTests(DecorexApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter() } };
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<HttpClient> CustomerAsync()
    {
        var authClient = factory.CreateClient();
        var login = await authClient.PostAsJsonAsync("/api/v1/auth/login",
            new LoginRequest(DevelopmentDataSeeder.Customer1Email, DevelopmentDataSeeder.DevPassword, false));
        login.EnsureSuccessStatusCode();
        var auth = await login.Content.ReadFromJsonAsync<AuthResponse>(JsonOpts);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task PausedStore_MergeSkipsHiddenAndDiscontinued_EnforcesAggregateLimit_AndStaleLineBecomesUnavailable()
    {
        using var client = await CustomerAsync();
        Guid visible, hidden, discontinued;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var settings = await db.StoreSettings.SingleAsync();
            settings.IsStorePaused = true;
            var products = await db.Products.Include(p => p.Variants).Where(p => p.IsPublished && p.Kind != ProductKind.CustomTemplate &&
                p.Variants.Any(v => v.IsActive && (v.OnHandQty > 0 || v.AllowBackorder))).OrderBy(p => p.Slug).Take(3).ToListAsync();
            Assert.Equal(3, products.Count);
            visible = products[0].Variants.First(v => v.IsActive && (v.OnHandQty > 0 || v.AllowBackorder)).Id;
            hidden = products[1].Variants.First(v => v.IsActive && (v.OnHandQty > 0 || v.AllowBackorder)).Id;
            discontinued = products[2].Variants.First(v => v.IsActive && (v.OnHandQty > 0 || v.AllowBackorder)).Id;
            products[1].IsPublished = false;
            products[2].IsDiscontinued = true;
            await db.SaveChangesAsync();
        }
        var merged = await client.PostAsJsonAsync("/api/v1/cart/merge", new MergeCartRequest([
            new AddCartItemRequest(visible, 1), new AddCartItemRequest(hidden, 1), new AddCartItemRequest(discontinued, 1)]));
        merged.EnsureSuccessStatusCode();
        var cart = await merged.Content.ReadFromJsonAsync<CartDto>(JsonOpts);
        var line = Assert.Single(cart!.Items);
        Assert.Equal(visible, line.VariantId);
        Assert.Equal(1, line.Quantity);
        var invalid = await client.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(hidden, 1));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var oversizedMerge = await client.PostAsJsonAsync("/api/v1/cart/merge", new MergeCartRequest([
            new AddCartItemRequest(visible, 60), new AddCartItemRequest(visible, 40)]));
        Assert.Equal(HttpStatusCode.BadRequest, oversizedMerge.StatusCode);
        Assert.Contains("CART_QUANTITY_LIMIT", await oversizedMerge.Content.ReadAsStringAsync());
        var oversizedAdd = await client.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(visible, 100));
        Assert.Equal(HttpStatusCode.BadRequest, oversizedAdd.StatusCode);
        Assert.Equal(1, Assert.Single((await client.GetFromJsonAsync<CartDto>("/api/v1/cart", JsonOpts))!.Items).Quantity);
        // The pause permits account/cart browsing, NOT new purchasing or shipping calls.
        var addresses = await client.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", JsonOpts);
        var blocked = await client.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses![0].Id, BuyNowItem: new BuyNowItemInput(visible, 1)));
        Assert.NotEqual(HttpStatusCode.Created, blocked.StatusCode);
        Assert.Contains("StoreActive", await blocked.Content.ReadAsStringAsync());
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var product = await db.ProductVariants.Include(v => v.Product).SingleAsync(v => v.Id == visible);
            product.Product.IsPublished = false;
            await db.SaveChangesAsync();
            Assert.Empty(await db.Orders.ToListAsync());
            Assert.Empty(await db.PaymentObligations.ToListAsync());
        }
        cart = await client.GetFromJsonAsync<CartDto>("/api/v1/cart", JsonOpts);
        Assert.Equal(ProductAvailabilityStatus.Unavailable, Assert.Single(cart!.Items).AvailabilityStatus);
        var grow = await client.PatchAsJsonAsync($"/api/v1/cart/items/{line.ItemId}", new UpdateCartItemQuantityRequest(2));
        Assert.Equal(HttpStatusCode.BadRequest, grow.StatusCode);
        var remove = await client.DeleteAsync($"/api/v1/cart/items/{line.ItemId}");
        remove.EnsureSuccessStatusCode();
        Assert.Empty((await remove.Content.ReadFromJsonAsync<CartDto>(JsonOpts))!.Items);
    }

    [Fact]
    public async Task ConcurrentFirstCartAndAdds_CreateOneCartAndRetainEachIncrement_WithoutExceedingLimit()
    {
        using var client = await CustomerAsync();
        var product = await factory.CreateClient().GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", JsonOpts);
        var variant = product!.Variants[0].Id;
        // The isolated clean-seed database has no customer order or active checkout. Remove only this customer test cart if seeded.
        var profile = await client.GetFromJsonAsync<UserProfileDto>("/api/v1/auth/me", JsonOpts);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cart = await db.Carts.Include(c => c.Items).SingleOrDefaultAsync(c => c.CustomerId == profile!.Id);
            if (cart is not null)
            {
                db.CartItems.RemoveRange(cart.Items);
                db.Carts.Remove(cart);
            }
            await db.SaveChangesAsync();
        }
        var requests = Enumerable.Range(0, 12).Select(_ => client.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(variant, 1)))
            .Concat(Enumerable.Range(0, 4).Select(_ => client.GetAsync("/api/v1/cart")));
        var replies = await Task.WhenAll(requests);
        Assert.All(replies, r => r.EnsureSuccessStatusCode());
        var actual = await client.GetFromJsonAsync<CartDto>("/api/v1/cart", JsonOpts);
        var line = Assert.Single(actual!.Items);
        Assert.Equal(12, line.Quantity);
        (await client.PatchAsJsonAsync($"/api/v1/cart/items/{line.ItemId}", new UpdateCartItemQuantityRequest(95))).EnsureSuccessStatusCode();
        replies = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.PostAsJsonAsync("/api/v1/cart/items", new AddCartItemRequest(variant, 1))));
        Assert.Equal(5, replies.Count(x => x.IsSuccessStatusCode));
        Assert.Equal(5, replies.Count(x => x.StatusCode == HttpStatusCode.BadRequest));
        actual = await client.GetFromJsonAsync<CartDto>("/api/v1/cart", JsonOpts);
        Assert.Equal(100, Assert.Single(actual!.Items).Quantity);
        using var verify = factory.Services.CreateScope();
        var ctx = verify.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await ctx.Carts.CountAsync(c => c.CustomerId == profile!.Id));
        Assert.Equal(1, await ctx.CartItems.CountAsync(i => i.CartId == actual.CartId));
    }
}
