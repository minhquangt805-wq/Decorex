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
public sealed class P0_5_CustomChatCursorMultiMediaSupportTests : IAsyncLifetime
{
    public Task InitializeAsync() => _factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DecorexApiFactory _factory;
    private readonly HttpClient _guest;

    public P0_5_CustomChatCursorMultiMediaSupportTests(DecorexApiFactory factory)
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
    public async Task CustomChat_BoundedCursorPagination_MultiMedia_SupportResolveReopen_And_NotificationsReadAll()
    {
        var customer1 = await LoginAsAsync(DevelopmentDataSeeder.Customer1Email);
        var customer2 = await LoginAsAsync(DevelopmentDataSeeder.Customer2Email);
        var seller = await LoginAsAsync(DevelopmentDataSeeder.SellerEmail);
        var owner = await LoginAsAsync(DevelopmentDataSeeder.OwnerEmail);

        var refMedia1 = await MediaFixture.UploadImageAsync(customer1, MediaAccessScope.PrivateCustomRequest);
        var refMedia2 = await MediaFixture.UploadImageAsync(customer1, MediaAccessScope.PrivateCustomRequest);

        // 1. Custom request with Quantity=3 and multiple reference media IDs
        var custom = await (await customer1.PostAsJsonAsync("/api/v1/custom-requests",
            new CreateCustomRequestDto("Multi-Media Bouquet Set", "3 matching crochet bouquets", 900_000, null, null,
                Quantity: 3, ReferenceMediaIds: new List<Guid> { refMedia1, refMedia2 })))
            .Content.ReadFromJsonAsync<CustomRequestDetailDto>(JsonOpts);
        Assert.Equal(3, custom!.Quantity);
        Assert.Equal(2, custom.ReferenceMediaIds!.Count);
        Assert.Equal(HttpStatusCode.OK, (await seller.GetAsync($"/api/v1/media/{refMedia1}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/media/{refMedia1}")).StatusCode);
        var foreign = await MediaFixture.UploadImageAsync(customer2, MediaAccessScope.PrivateCustomRequest);
        var wrongScope = await MediaFixture.UploadImageAsync(customer1, MediaAccessScope.PublicAvatar);
        var messagePath = $"/api/v1/custom-requests/{custom.Id}/messages";
        Assert.Equal(HttpStatusCode.Forbidden, (await customer1.PostAsJsonAsync(messagePath, new SendCustomMessageRequest("Foreign", foreign, "foreign-id"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer1.PostAsJsonAsync(messagePath, new SendCustomMessageRequest("Wrong scope", wrongScope, "wrong-scope"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await customer1.PostAsJsonAsync(messagePath, new SendCustomMessageRequest("Missing", Guid.NewGuid(), "missing-id"))).StatusCode);


        // 2. Send 5 messages & verify cursor pagination with limit=2
        for (int i = 1; i <= 5; i++)
        {
            await Task.Delay(5);
            (await customer1.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/messages",
                new SendCustomMessageRequest($"Message #{i}", null, $"p05-msg-{i}-{Guid.NewGuid():N}",
                    new List<Guid> { refMedia1, refMedia2 }))).EnsureSuccessStatusCode();
        }

        // Owner & Customer2 blocked from bounded GET /messages (403)
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync($"/api/v1/custom-requests/{custom.Id}/messages?limit=2")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer2.GetAsync($"/api/v1/custom-requests/{custom.Id}/messages?limit=2")).StatusCode);

        var page1 = await customer1.GetFromJsonAsync<CustomDesignMessagePageDto>($"/api/v1/custom-requests/{custom.Id}/messages?limit=2", JsonOpts);
        Assert.Equal(2, page1!.Messages.Count);
        Assert.True(page1.HasMore);
        Assert.NotNull(page1.NextBeforeUtc);
        Assert.Equal("Message #4", page1.Messages[0].Body);
        Assert.Equal("Message #5", page1.Messages[1].Body);
        Assert.Equal(2, page1.Messages[0].AttachmentMediaIds!.Count);

        var page2 = await customer1.GetFromJsonAsync<CustomDesignMessagePageDto>(
            $"/api/v1/custom-requests/{custom.Id}/messages?limit=2&beforeUtc={Uri.EscapeDataString(page1.NextBeforeUtc.Value.ToString("O"))}", JsonOpts);
        Assert.Equal(2, page2!.Messages.Count);
        Assert.True(page2.HasMore);
        Assert.Equal("Message #2", page2.Messages[0].Body);
        Assert.Equal("Message #3", page2.Messages[1].Body);

        // 3. Multi-media revision & proof (>10 attachments rejected with 400!)
        var tooMany = Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToList();
        var tooManyResp = await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/revisions",
            new ProposeDesignRevisionRequest("Too many photos", null, tooMany));
        Assert.Equal(HttpStatusCode.BadRequest, tooManyResp.StatusCode);

        var rev = await (await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/revisions",
            new ProposeDesignRevisionRequest("Sketch v1 with 2 angles", null, new List<Guid> { await MediaFixture.UploadImageAsync(seller, MediaAccessScope.PrivateCustomRequest, custom.Id), await MediaFixture.UploadImageAsync(seller, MediaAccessScope.PrivateCustomRequest, custom.Id) })))
            .Content.ReadFromJsonAsync<CustomDesignRevisionDto>(JsonOpts);
        Assert.Equal(2, rev!.PreviewMediaIds!.Count);

        var earlyProof = await seller.PostAsJsonAsync($"/api/v1/custom-requests/{custom.Id}/proofs",
            new SubmitFinishedProofRequest("Finished photos", null, new List<Guid> { Guid.NewGuid(), Guid.NewGuid() }));
        Assert.Equal(HttpStatusCode.Conflict, earlyProof.StatusCode);
        Assert.Contains("PRODUCTION_REQUIRED", await earlyProof.Content.ReadAsStringAsync());

        // 4. Support thread Resolve (SellerOnly) and Reopen (Customer)
        var conv = await customer1.GetFromJsonAsync<SupportConversationDto>("/api/v1/support/my-conversation", JsonOpts);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer1.PostAsync($"/api/v1/support/conversations/{conv!.Id}/resolve", null)).StatusCode);

        var resolved = await (await seller.PostAsync($"/api/v1/support/conversations/{conv.Id}/resolve", null))
            .Content.ReadFromJsonAsync<SupportConversationDto>(JsonOpts);
        Assert.Equal(SupportThreadStatus.Resolved, resolved!.Status);

        var reopened = await (await customer1.PostAsync($"/api/v1/support/conversations/{conv.Id}/reopen", null))
            .Content.ReadFromJsonAsync<SupportConversationDto>(JsonOpts);
        Assert.Equal(SupportThreadStatus.Open, reopened!.Status);

        // 5. Notifications read-all
        var readAllResp = await customer1.PostAsync("/api/v1/notifications/read-all", null);
        Assert.Equal(HttpStatusCode.NoContent, readAllResp.StatusCode);
    }
}
