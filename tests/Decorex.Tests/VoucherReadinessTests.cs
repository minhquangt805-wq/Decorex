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
public sealed class VoucherReadinessTests(DecorexApiFactory factory):IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web){Converters={new JsonStringEnumConverter()}};
    public Task InitializeAsync()=>factory.ResetToCleanSeedAsync();
    public Task DisposeAsync()=>Task.CompletedTask;
    private async Task<HttpClient> Login(string email)
    {
        var c=factory.CreateClient();
        var r=await c.PostAsJsonAsync("/api/v1/auth/login",new LoginRequest(email,DevelopmentDataSeeder.DevPassword,false));
        r.EnsureSuccessStatusCode();
        c.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",(await r.Content.ReadFromJsonAsync<AuthResponse>(Json))!.AccessToken);return c;
    }
    [Fact]
    public async Task VoucherScheduleDiscountAndPrivateManagementAreConsistent()
    {
        using var seller=await Login(DevelopmentDataSeeder.SellerEmail);
        using var customer=await Login(DevelopmentDataSeeder.Customer1Email);
        using var guest=factory.CreateClient();
        var now=DateTimeOffset.UtcNow;
        var req=new CreateVoucherRequest("QA-FUTURE","QA future","QA future",VoucherDiscountType.Percentage,15,null,0,10,null,now.AddHours(1),now.AddDays(2));
        Assert.Equal(HttpStatusCode.BadRequest,(await seller.PostAsJsonAsync("/api/v1/vouchers",req with{DiscountValue=101})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await seller.PostAsJsonAsync("/api/v1/vouchers",req with{ExpiresAtUtc=now})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await seller.PostAsJsonAsync("/api/v1/vouchers",req with{MaxDiscountVnd=-1})).StatusCode);
        var created=await seller.PostAsJsonAsync("/api/v1/vouchers",req,Json);created.EnsureSuccessStatusCode();
        var v=(await created.Content.ReadFromJsonAsync<VoucherDto>(Json))!;
        Assert.DoesNotContain((await guest.GetFromJsonAsync<List<VoucherDto>>("/api/v1/vouchers",Json))!,x=>x.Id==v.Id);
        Assert.Equal(HttpStatusCode.Forbidden,(await customer.GetAsync("/api/v1/vouchers/manage")).StatusCode);
        Assert.Contains((await seller.GetFromJsonAsync<List<VoucherDto>>("/api/v1/vouchers/manage",Json))!,x=>x.Id==v.Id&&x.StartsAtUtc.HasValue);
        var profile=(await customer.GetFromJsonAsync<UserProfileDto>("/api/v1/auth/me",Json))!;
        var privateGrant=await seller.PostAsJsonAsync("/api/v1/vouchers",req with{Code="QA-PRIVATE",IsPrivate=true,AssignedCustomerId=profile.Id,StartsAtUtc=now.AddMinutes(-1)},Json);
        privateGrant.EnsureSuccessStatusCode();
        var grant=(await privateGrant.Content.ReadFromJsonAsync<VoucherDto>(Json))!;
        Assert.DoesNotContain((await guest.GetFromJsonAsync<List<VoucherDto>>("/api/v1/vouchers",Json))!,x=>x.Id==grant.Id);
        Assert.Contains((await customer.GetFromJsonAsync<List<VoucherDto>>("/api/v1/vouchers/my-wallet",Json))!,x=>x.Id==grant.Id&&x.AssignedCustomerId==null);
        var updated=await seller.PutAsJsonAsync($"/api/v1/vouchers/{grant.Id}",new UpdateVoucherRequest("QA disabled","QA disabled",0,10,null,false,now.AddDays(1)));
        updated.EnsureSuccessStatusCode();
        var after=(await updated.Content.ReadFromJsonAsync<VoucherDto>(Json))!;
        Assert.True(after.IsPrivate);Assert.Equal(profile.Id,after.AssignedCustomerId);Assert.False(after.IsActive);
        Assert.DoesNotContain((await customer.GetFromJsonAsync<List<VoucherDto>>("/api/v1/vouchers/my-wallet",Json))!,x=>x.Id==grant.Id);
    }
}
