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
public sealed class PaymentInstructionsReadinessTests(DecorexApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync()=>factory.ResetToCleanSeedAsync();
    public Task DisposeAsync()=>Task.CompletedTask;
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}};
    private async Task<HttpClient> Login(string email)
    {
        var c=factory.CreateClient();
        var r=await c.PostAsJsonAsync("/api/v1/auth/login",new LoginRequest(email,DevelopmentDataSeeder.DevPassword,false));r.EnsureSuccessStatusCode();
        c.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",(await r.Content.ReadFromJsonAsync<AuthResponse>(Json))!.AccessToken);return c;
    }
    [Fact]
    public async Task PaymentInstructionsReadOnly_ExactRemaining_RejectOtherCustomerAndSettled()
    {
        using var customer=await Login(DevelopmentDataSeeder.Customer1Email);
        using var other=await Login(DevelopmentDataSeeder.Customer2Email);
        using var guest=factory.CreateClient();
        var address=(await customer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses",Json))![0];
        var product=(await guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet",Json))!;
        var response=await customer.PostAsJsonAsync("/api/v1/orders",new PlaceOrderRequest(address.Id,PreferCodForRemainingBalance:false,BuyNowItem:new BuyNowItemInput(product.Variants[0].Id,1)));
        response.EnsureSuccessStatusCode();var order=(await response.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        var obligation=order.Obligations.First(x=>x.Status==ObligationStatus.Pending&&x.QrCodePayload is not null);
        string path=$"/api/v1/orders/{order.Id}/obligations/{obligation.Id}/payment-instructions";
        var first=(await customer.GetFromJsonAsync<PaymentInstructionsDto>(path,Json))!;
        Assert.True(first.IsSimulated);Assert.Equal(obligation.AmountVnd,first.AmountDueVnd);
        Assert.Equal(HttpStatusCode.NotFound,(await other.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,(await guest.GetAsync(path)).StatusCode);
        async Task Receive(long amount)
        {
            using var message=new HttpRequestMessage(HttpMethod.Post,"/api/v1/webhooks/sepay");
            message.Headers.Authorization=new AuthenticationHeaderValue("Apikey","test-sepay-secret-123");
            message.Content=JsonContent.Create(new SePayWebhookPayload($"QA-{Guid.NewGuid():N}","in",amount,obligation.PaymentReference,"SIMBANK","0000000000",DateTimeOffset.UtcNow.ToString("O")));
            (await guest.SendAsync(message)).EnsureSuccessStatusCode();
        }
        long part=obligation.AmountVnd/2;
        await Receive(part);
        var partial=(await customer.GetFromJsonAsync<PaymentInstructionsDto>(path,Json))!;
        Assert.Equal(obligation.AmountVnd-part,partial.AmountDueVnd);Assert.Contains($"AMT={partial.AmountDueVnd}",partial.QrCodePayload);
        await Receive(obligation.AmountVnd-part);
        Assert.Equal(HttpStatusCode.Conflict,(await customer.GetAsync(path)).StatusCode);
        var settled=(await customer.GetFromJsonAsync<OrderDetailDto>($"/api/v1/orders/{order.Id}",Json))!;
        Assert.Equal(ObligationStatus.Paid,settled.Obligations.Single(x=>x.Id==obligation.Id).Status);
    }
}
