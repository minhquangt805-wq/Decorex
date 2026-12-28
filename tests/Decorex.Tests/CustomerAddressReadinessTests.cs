using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Xunit;

namespace Decorex.Tests;

[Collection("DecorexPostgres")]
public sealed class CustomerAddressReadinessTests(DecorexApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string Path = "/api/v1/addresses";

    private async Task<HttpClient> LoginAsync(string email)
    {
        using var guest = factory.CreateClient();
        var response = await guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, DevelopmentDataSeeder.DevPassword, false));
        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(Json);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",auth!.AccessToken);
        return client;
    }

    [Fact]
    public async Task Address_MultipleConcurrentWritesKeepExactlyOneDefault_AndEnforceOwnership()
    {
        using var customer = await LoginAsync(DevelopmentDataSeeder.Customer1Email);
        using var other = await LoginAsync(DevelopmentDataSeeder.Customer2Email);
        var request = new UpsertCustomerAddressRequest("Synthetic customer","0901112223","01","00004","QA test address",true);
        var results = await Task.WhenAll(Enumerable.Range(0,6).Select(i => customer.PostAsJsonAsync(Path,request with { StreetLine = $"QA {i}" })));
        foreach(var response in results) response.EnsureSuccessStatusCode();
        var all = (await customer.GetFromJsonAsync<List<CustomerAddressDto>>(Path,Json))!;
        Assert.Single(all,a=>a.IsDefault);
        var current = all.Single(a=>a.IsDefault);
        var update = await customer.PutAsJsonAsync($"{Path}/{current.Id}",request with { IsDefault = false });
        update.EnsureSuccessStatusCode();
        Assert.True((await update.Content.ReadFromJsonAsync<CustomerAddressDto>(Json))!.IsDefault);
        var crossUpdate = await other.PutAsJsonAsync($"{Path}/{current.Id}",request);
        Assert.Equal(HttpStatusCode.Forbidden,crossUpdate.StatusCode);
        var mismatched = await customer.PutAsJsonAsync($"{Path}/{current.Id}",request with { ProvinceCode = "79" });
        Assert.Equal(HttpStatusCode.BadRequest,mismatched.StatusCode);
        var writes = await Task.WhenAll(customer.DeleteAsync($"{Path}/{current.Id}"),customer.PostAsJsonAsync(Path,request with { StreetLine = "QA new default" }));
        foreach(var response in writes) response.EnsureSuccessStatusCode();
        all = (await customer.GetFromJsonAsync<List<CustomerAddressDto>>(Path,Json))!;
        Assert.Single(all,a=>a.IsDefault);
        Assert.DoesNotContain(all,a=>a.Id==current.Id);
    }

    [Fact]
    public async Task Address_OfficialLocalities_AllProvincesAndWardsAccessible()
    {
        using var guest = factory.CreateClient();
        var meta=(await guest.GetFromJsonAsync<LocalityCatalogMetaDto>("/api/v1/localities/meta",Json))!;
        var provinces=(await guest.GetFromJsonAsync<List<ProvinceDto>>("/api/v1/localities/provinces?limit=100",Json))!;
        Assert.Equal(34,provinces.Count);
        var count=0;
        foreach(var p in provinces)
        {
            var wards=(await guest.GetFromJsonAsync<List<WardDto>>($"/api/v1/localities/provinces/{p.Code}/wards?limit=200",Json))!;
            Assert.NotEmpty(wards);
            Assert.All(wards,w=>Assert.Equal(p.Code,w.ProvinceCode));
            Assert.Equal(wards.Count,wards.Select(w=>w.Code).Distinct().Count());
            count+=wards.Count;
        }
        Assert.Equal(meta.WardCount,count);
        Assert.Equal(3321,count);
    }
}
