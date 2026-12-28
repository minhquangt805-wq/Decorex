using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Entities;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class CatalogDisplayedPriceSortTests(DecorexApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    { Converters = { new JsonStringEnumConverter() } };
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task PriceAscendingAndDescending_SortByDisplayedActiveMinimum_StableAcrossPagesAndFilters()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var categoryId = await db.Categories.Select(c => c.Id).FirstAsync();
            Product Make(int suffix, string slug, bool published, params (long Price, bool Active)[] prices)
            {
                var id = Guid.Parse($"00000000-0000-0000-0000-{suffix:D12}");
                return new Product { Id = id, Slug = slug, NameVi = slug, NameEn = slug, CategoryId = categoryId,
                    Kind = ProductKind.Stocked, IsPublished = published,
                    Variants = prices.Select((x, i) => new ProductVariant { Sku = $"SORT-MIN-{suffix}-{i}",
                        NameVi = "V", NameEn = "V", PriceVnd = x.Price, IsActive = x.Active, OnHandQty = 5 }).ToList() };
            }
            db.Products.AddRange(
                Make(1, "sort-min-cheap-high-max", true, (20_000,true), (900_000,true), (1_000,false)),
                Make(2, "sort-min-cheap-tie", true, (20_000,true), (50_000,true)),
                Make(3, "sort-min-expensive", true, (100_000,true), (100_000,true)),
                Make(4, "sort-min-hidden", false, (999_000,true)),
                Make(5, "sort-min-no-active", true, (999_999,false)));
            await db.SaveChangesAsync();
        }
        using var guest = factory.CreateClient();
        async Task<PagedResult<ProductSummaryDto>> Read(string sort, int pageSize=24, int page=1, string extra="&showroomStock=all") =>
            (await guest.GetFromJsonAsync<PagedResult<ProductSummaryDto>>($"/api/v1/catalog/products?search=sort-min&sortBy={sort}&pageSize={pageSize}&page={page}{extra}", JsonOpts))!;
        var ascending = await Read("price_asc");
        Assert.Equal(new[] {"sort-min-cheap-high-max", "sort-min-cheap-tie", "sort-min-expensive"}, ascending.Items.Select(x => x.Slug));
        Assert.Equal(new long[] {20_000,20_000,100_000}, ascending.Items.Select(x => x.MinPriceVnd));
        var descending = await Read("price_desc");
        Assert.Equal(new[] {"sort-min-expensive", "sort-min-cheap-high-max", "sort-min-cheap-tie"}, descending.Items.Select(x => x.Slug));
        Assert.Equal(new long[] {100_000,20_000,20_000}, descending.Items.Select(x => x.MinPriceVnd));
        Assert.Equal(3, descending.TotalCount);
        foreach (var direction in new[] {"price_asc", "price_desc"})
        {
            var expected = direction == "price_asc" ? ascending.Items : descending.Items;
            for (int page=1; page<=3; page++)
            {
                var one = await Read(direction,1,page);
                Assert.Equal(expected[page-1].Id, Assert.Single(one.Items).Id);
                Assert.Equal(3,one.TotalCount);
            }
        }
        // Same-variant matching remains intact, but sorting must match card's displayed minimum (all active variants).
        var filtered = await Read("price_desc",extra:"&showroomStock=all&minPriceVnd=90000");
        Assert.Equal(new[] {"sort-min-expensive", "sort-min-cheap-high-max"}, filtered.Items.Select(x => x.Slug));
        Assert.Equal(new long[] {100_000,20_000}, filtered.Items.Select(x => x.MinPriceVnd));
        // Legacy catalog without showroom exclusion retains no-active summary at displayed zero, not hidden variant prices.
        var legacy = await Read("price_asc",extra:"");
        Assert.Equal("sort-min-no-active", legacy.Items[0].Slug);
        Assert.Equal(0, legacy.Items[0].MinPriceVnd);
        Assert.Equal("sort-min-no-active", (await Read("price_desc",extra:"")).Items[^1].Slug);
    }
}
