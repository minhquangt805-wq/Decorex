using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class ProductionReadinessSettingsTests(DecorexApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}};
    private static async Task LoginAsync(HttpClient c,string email)
    {
        var r=await c.PostAsJsonAsync("/api/v1/auth/login",new LoginRequest(email,DevelopmentDataSeeder.DevPassword,false));
        r.EnsureSuccessStatusCode();
        var auth=(await r.Content.ReadFromJsonAsync<AuthResponse>(Json))!;
        c.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",auth.AccessToken);
    }
    [Fact]
    public async Task SettingsVersionPreventsLostUpdateAndPickupIsPrivate()
    {
        using var seller=factory.CreateClient();await LoginAsync(seller,DevelopmentDataSeeder.SellerEmail);
        using var anonymous=factory.CreateClient();
        var s=(await seller.GetFromJsonAsync<StoreSettingsDto>("/api/v1/store/settings",Json))!;
        Assert.NotNull(s.PickupWardCode);
        var publicSettings=(await anonymous.GetFromJsonAsync<StoreSettingsDto>("/api/v1/store/settings",Json))!;
        Assert.Null(publicSettings.PickupAddressLine);Assert.Null(publicSettings.PickupProvinceCode);Assert.Null(publicSettings.PickupWardCode);
        var req=new UpdateStoreSettingsRequest(s.StoreNameVi,s.StoreNameEn,"0900000000","qa@example.invalid",s.PickupAddressLine,s.PickupProvinceCode,s.PickupWardCode,true,s.CodEnabled,s.MaxCodAmountVnd,s.DefaultCatalogDepositPercent,s.MadeToOrderDepositPercent,s.CustomOrderDepositPercent,s.GlobalBackorderCapacityLimit,false,s.LoyaltyProgramEnabled,s.FreeAiAssistantEnabled,ExpectedSettingsVersion:s.SettingsVersion);
        var writes=await Task.WhenAll(seller.PutAsJsonAsync("/api/v1/store/settings",req with{StoreNameVi="QA A"}),seller.PutAsJsonAsync("/api/v1/store/settings",req with{StoreNameVi="QA B"}));
        Assert.Single(writes,r=>r.IsSuccessStatusCode);Assert.Single(writes,r=>r.StatusCode==HttpStatusCode.Conflict);
        var after=(await seller.GetFromJsonAsync<StoreSettingsDto>("/api/v1/store/settings",Json))!;
        Assert.Equal(s.SettingsVersion+1,after.SettingsVersion);
        var bad=await seller.PutAsJsonAsync("/api/v1/store/settings",req with{ExpectedSettingsVersion=after.SettingsVersion,PickupProvinceCode=null});
        Assert.Equal(HttpStatusCode.BadRequest,bad.StatusCode);
    }
    [Fact]
    public async Task DisabledCarrierBlocksQuotesAndOrdersEvenIfOldConfigSaysReady()
    {
        var adapter=new DisabledShippingAdapter();
        Assert.False(adapter.IsSimulated);
        var request=new ShippingQuoteRequest("01","00004","19","00004",200,0);
        await Assert.ThrowsAsync<PrerequisiteMissingException>(()=>adapter.GetQuoteAsync(request,default));
        await Assert.ThrowsAsync<PrerequisiteMissingException>(()=>adapter.CreateShipmentAsync("synthetic",request,default));
        await Assert.ThrowsAsync<PrerequisiteMissingException>(()=>adapter.LookupShipmentByReferenceAsync("synthetic",default));
        using var isolated=factory.WithWebHostBuilder(b=>b.ConfigureTestServices(services=>{services.RemoveAll<IShippingProvider>();services.AddScoped<IShippingProvider,DisabledShippingAdapter>();}));
        using var customer=isolated.CreateClient();await LoginAsync(customer,DevelopmentDataSeeder.Customer1Email);
        using var guest=isolated.CreateClient();
        var addresses=(await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses",Json))!;
        var prod=(await guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet",Json))!;
        var response=await customer.PostAsJsonAsync("/api/v1/orders",new PlaceOrderRequest(addresses[0].Id,BuyNowItem:new BuyNowItemInput(prod.Variants[0].Id,1)));
        Assert.Equal(HttpStatusCode.Conflict,response.StatusCode);
        Assert.Contains("VerifiedShippingProvider",await response.Content.ReadAsStringAsync());
        using var seller=isolated.CreateClient();await LoginAsync(seller,DevelopmentDataSeeder.SellerEmail);
        var verified=await seller.PostAsync("/api/v1/store/verify-providers",null);verified.EnsureSuccessStatusCode();
        Assert.False((await verified.Content.ReadFromJsonAsync<ProviderConnectionStatusDto>(Json))!.ShippingReady);
    }
}
