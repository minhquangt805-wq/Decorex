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
public sealed class SellerCatalogReadinessTests(DecorexApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}};
    public Task InitializeAsync()=>factory.ResetToCleanSeedAsync();
    public Task DisposeAsync()=>Task.CompletedTask;
    private async Task<HttpClient> Login(string email)
    {
        var c=factory.CreateClient();
        var r=await c.PostAsJsonAsync("/api/v1/auth/login",new LoginRequest(email,DevelopmentDataSeeder.DevPassword,false));
        r.EnsureSuccessStatusCode();
        c.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",(await r.Content.ReadFromJsonAsync<AuthResponse>(Json))!.AccessToken);
        return c;
    }
    private static UpdateVariantManagementRequest Request(VariantManagementDto v)=>new(v.StateFingerprint,v.Variant.NameVi,v.Variant.NameEn,v.Variant.PriceVnd,v.Variant.AllowBackorder,v.BackorderCapacityLimit,v.Variant.EstimatedLeadTimeDays,v.LowStockThreshold,v.PackingProfileId,v.IsActive,DepositModeOverride:v.Variant.DepositModeOverride,DepositPercentOverride:v.Variant.DepositPercentOverride,DepositFixedVndOverride:v.Variant.DepositFixedVndOverride);
    [Fact]
    public async Task SellerVariantEditingIsAuthorizedVersionedAndProtectsPublishedProducts()
    {
        using var seller=await Login(DevelopmentDataSeeder.SellerEmail);
        using var customer=await Login(DevelopmentDataSeeder.Customer1Email);
        using var guest=factory.CreateClient();
        var p=(await guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet",Json))!;
        var path=$"/api/v1/catalog/products/{p.Id}/variants/manage";
        Assert.Equal(HttpStatusCode.Unauthorized,(await guest.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await customer.GetAsync(path)).StatusCode);
        var rows=(await seller.GetFromJsonAsync<List<VariantManagementDto>>(path,Json))!;
        var v=rows.First(x=>x.IsActive);
        var edit=$"/api/v1/catalog/variants/{v.Variant.Id}";
        var req=Request(v);
        Assert.Equal(HttpStatusCode.Forbidden,(await customer.PutAsJsonAsync(edit,req)).StatusCode);
        var invalid=await seller.PutAsJsonAsync(edit,req with{DepositModeOverride=DepositCalculationMode.Percentage,DepositPercentOverride=null,DepositFixedVndOverride=null});
        Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);
        var changed=await seller.PutAsJsonAsync(edit,req with{NameVi="QA variant edited",DepositModeOverride=null,DepositPercentOverride=null,DepositFixedVndOverride=null});
        changed.EnsureSuccessStatusCode();
        var after=(await changed.Content.ReadFromJsonAsync<VariantManagementDto>(Json))!;
        Assert.Equal("QA variant edited",after.Variant.NameVi);
        Assert.NotEqual(v.StateFingerprint,after.StateFingerprint);
        Assert.Equal(v.Variant.Sku,after.Variant.Sku);
        Assert.Equal(v.OnHandQty,after.OnHandQty);
        Assert.Equal(HttpStatusCode.Conflict,(await seller.PutAsJsonAsync(edit,req)).StatusCode);
        using(var scope=factory.Services.CreateScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var variants=await db.ProductVariants.Where(x=>x.ProductId==p.Id).ToListAsync();
            foreach(var x in variants.Where(x=>x.Id!=v.Variant.Id))x.IsActive=false;
            var current=variants.Single(x=>x.Id==v.Variant.Id);
            current.AllowBackorder=true;current.BackorderCapacityLimit=10;current.BackorderUsedQty=2;
            await db.SaveChangesAsync();
        }
        after=(await seller.GetFromJsonAsync<List<VariantManagementDto>>(path,Json))!.Single(x=>x.Variant.Id==v.Variant.Id);
        var currentReq=Request(after);
        var deactivate=await seller.PutAsJsonAsync(edit,currentReq with{IsActive=false});
        Assert.Equal(HttpStatusCode.Conflict,deactivate.StatusCode);
        Assert.Contains("LAST_ACTIVE_VARIANT",await deactivate.Content.ReadAsStringAsync());
        var cap=await seller.PutAsJsonAsync(edit,currentReq with{BackorderCapacityLimit=1});
        Assert.Equal(HttpStatusCode.Conflict,cap.StatusCode);
        Assert.Contains("BACKORDER_CAPACITY_IN_USE",await cap.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task PublishedProductCannotLoseAllGalleryAndInvalidPublicationCannotBypassRequirements()
    {
        using var seller=await Login(DevelopmentDataSeeder.SellerEmail);
        using var guest=factory.CreateClient();
        var p=(await guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet",Json))!;
        var gallery=await seller.PutAsJsonAsync($"/api/v1/catalog/products/{p.Id}/gallery",new UpdateProductGalleryRequest([]));
        Assert.False(gallery.IsSuccessStatusCode);
        var after=(await guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet",Json))!;
        Assert.Equal(p.PrimaryImageUrl,after.PrimaryImageUrl);
        using(var scope=factory.Services.CreateScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var settings=await db.StoreSettings.SingleAsync();
            settings.PickupAddressLine=null;
            await db.SaveChangesAsync();
        }
        var draft=new CreateProductRequest("qa-disallowed-publish","QA test","QA test","QA description","QA description",p.Category.Id,null,p.Kind,true,[new CreateProductVariantRequest("QA-UNPUBLISHED-1","QA","QA",10000,1,false,0,1,null)]);
        var publish=await seller.PostAsJsonAsync("/api/v1/catalog/products",draft,Json);
        Assert.False(publish.IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await guest.GetAsync("/api/v1/catalog/products/qa-disallowed-publish")).StatusCode);
    }
}
