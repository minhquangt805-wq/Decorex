using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class CustomCheckoutSelectionTests(DecorexApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters={new JsonStringEnumConverter()} };
    private async Task<HttpClient> LoginAsync(string email)
    {
        using var guest = factory.CreateClient();
        var r = await guest.PostAsJsonAsync("/api/v1/auth/login",new LoginRequest(email,DevelopmentDataSeeder.DevPassword,false));
        r.EnsureSuccessStatusCode();
        var auth = (await r.Content.ReadFromJsonAsync<AuthResponse>(Json))!;
        var c = factory.CreateClient(); c.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",auth.AccessToken); return c;
    }
    private async Task<Guid> AcceptedAsync(HttpClient customer,HttpClient seller)
    {
        var created = await customer.PostAsJsonAsync("/api/v1/custom-requests",new CreateCustomRequestDto("QA custom checkout","Synthetic requested design",500_000,DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14))));
        created.EnsureSuccessStatusCode();
        var custom = (await created.Content.ReadFromJsonAsync<CustomRequestDetailDto>(Json))!;
        var revision = await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/revisions",new ProposeDesignRevisionRequest("QA revision",null));revision.EnsureSuccessStatusCode();
        var rev = (await revision.Content.ReadFromJsonAsync<CustomDesignRevisionDto>(Json))!;
        (await customer.PostAsync($"/api/v1/custom-requests/{custom.Id}/revisions/{rev.Id}/approve",null)).EnsureSuccessStatusCode();
        var quote = await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/quotes",new CreateCustomQuoteRequest(450_000,30_000,200_000,5,5));quote.EnsureSuccessStatusCode();
        var q = (await quote.Content.ReadFromJsonAsync<CustomQuoteDto>(Json))!;
        (await customer.PostAsync($"/api/v1/custom-requests/{custom.Id}/quotes/{q.Id}/accept",null)).EnsureSuccessStatusCode();
        return custom.Id;
    }

    [Fact]
    public async Task ExplicitEmptySelectionNeverSelectsCartAndCustomOnlyPreservesCart()
    {
        using var customer = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        using var seller = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        using var guest = factory.CreateClient();
        var addresses=(await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses",Json))!;
        var product=(await guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet",Json))!;
        (await customer.PostAsJsonAsync("/api/v1/cart/items",new AddCartItemRequest(product.Variants[0].Id,1))).EnsureSuccessStatusCode();
        var before=(await customer.GetFromJsonAsync<CartDto>("/api/v1/cart",Json))!;
        Assert.NotEmpty(before.Items);
        var empty=await customer.PostAsJsonAsync("/api/v1/orders",new PlaceOrderRequest(addresses[0].Id,SelectedCartItemIds:[]));
        Assert.Equal(HttpStatusCode.BadRequest,empty.StatusCode);
        Assert.Contains("EMPTY_CHECKOUT",await empty.Content.ReadAsStringAsync());
        Guid id=await AcceptedAsync(customer,seller);
        var response=await customer.PostAsJsonAsync("/api/v1/orders",new PlaceOrderRequest(addresses[0].Id,AcceptedCustomRequestId:id,SelectedCartItemIds:[]));
        response.EnsureSuccessStatusCode();
        var order=(await response.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        Assert.Single(order.Items);
        var remaining=(await customer.GetFromJsonAsync<CartDto>("/api/v1/cart",Json))!;
        Assert.Equal(before.Items.Select(x=>x.ItemId).Order(),remaining.Items.Select(x=>x.ItemId).Order());
    }
    [Fact]
    public async Task CancellationAndConversionCannotBothSucceed()
    {
        using var customer = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        using var seller = await LoginAsync(DevelopmentDataSeeder.SellerEmail);
        var addresses=(await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses",Json))!;
        var id=await AcceptedAsync(customer,seller);
        var results=await Task.WhenAll(customer.PostAsJsonAsync("/api/v1/orders",new PlaceOrderRequest(addresses[0].Id,AcceptedCustomRequestId:id,SelectedCartItemIds:[])),customer.PostAsync($"/api/v1/custom-requests/{id}/cancel",null));
        Assert.Single(results,x=>x.IsSuccessStatusCode);
        var request=(await customer.GetFromJsonAsync<CustomRequestDetailDto>($"/api/v1/custom-requests/{id}",Json))!;
        if(results[0].IsSuccessStatusCode)
        {
            Assert.True(request.ConvertedOrderId.HasValue);
            Assert.NotEqual(CustomRequestStatus.Cancelled,request.Status);
        }
        else
        {
            Assert.Equal(CustomRequestStatus.Cancelled,request.Status);
            Assert.Null(request.ConvertedOrderId);
        }
    }
}
