using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Decorex.Api.Contracts;
using Decorex.Api.Data;
using Decorex.Api.Domain.Enums;
using Decorex.Api.Services;
using Decorex.Api.Shared;
using Decorex.Api.Shared.Adapters;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Decorex.Tests;

public sealed class SePayReadOnlyPollingTests
{
    private sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero); }
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        { Requests++; return Task.FromResult(respond(request)); }
    }
    private static SePayPollingOptions Ready() => new() { Enabled = true, LiveReadScopeVerified = true, AccessToken = "fake.oauth.read", BankAccountId = 19, StartDateVietnam = new DateOnly(2026,12,28) };
    private static LiveProviderSettings Bank() => new() { SePayBankAccountNumber = "0071000888888", SePayBankCode = "VCB" };
    private static HttpResponseMessage Page(int page, int total, bool wrongAccount = false, bool fractional = false)
    {
        var rows = Enumerable.Range((page-1)*100+1, Math.Min(100, total-(page-1)*100)).Select(id => new
        {
            id, bank_account_id = 19, bank_brand_name = "Vietcombank", account_number = wrongAccount ? "0071000888889" : "0071000888888",
            transaction_date = "2026-12-28 12:30:05", amount_in = id == 2 ? 0m : fractional ? 20_000.50m : 20_000m,
            amount_out = id == 2 ? 1000m : 0m, transaction_content = "DEC123", reference_number = "BANK-REF-" + id, code = "DEC123"
        });
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
        {
            status = "success", data = rows, meta = new { pagination = new { total, per_page = 100, current_page = page, last_page = (total+99)/100 } }
        }), Encoding.UTF8, "application/json") };
    }

    [Fact]
    public async Task SePayReadOnlyPoller_ReadsAllBoundedPagesAndCanonicalNumericInboundIds()
    {
        int requests = 0;
        var handler = new Handler(req =>
        {
            requests++;
            Assert.Equal(HttpMethod.Get, req.Method);
            Assert.Equal(SePayReadOnlyTransactionPoller.Endpoint, req.RequestUri!.GetLeftPart(UriPartial.Path));
            Assert.Equal("Bearer", req.Headers.Authorization?.Scheme);
            Assert.Equal("fake.oauth.read", req.Headers.Authorization?.Parameter);
            Assert.Contains("bank_account_id=19", req.RequestUri.Query);
            Assert.Contains("account_number=0071000888888", req.RequestUri.Query);
            Assert.Contains("from_date=2026-12-28&to_date=2026-12-28", req.RequestUri.Query);
            Assert.Contains($"page={requests}", req.RequestUri.Query);
            return Page(requests, 101);
        });
        using var http = new HttpClient(handler);
        var poller = new SePayReadOnlyTransactionPoller(http, Options.Create(Ready()), Options.Create(Bank()), new Clock());
        var inbound = await poller.ReadDayAsync(new DateOnly(2026,12,28), default);
        Assert.Equal(2, handler.Requests);
        Assert.Equal(100, inbound.Count);
        Assert.Equal("1", inbound[0].Id);
        Assert.DoesNotContain(inbound, p => p.Id == "2"); // outgoing transfer never enters payment pipeline
        Assert.Equal("101", inbound[^1].Id);
        Assert.Equal("BANK-REF-1", inbound[0].ReferenceCode);
        Assert.Equal("2026-12-28 12:30:05", inbound[0].TransactionDate);
        Assert.All(inbound, p => Assert.Equal(20_000L, p.TransferAmount));
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task SePayReadOnlyPoller_FailsClosedOnUnverifiedScopeOrResponse(int scenario)
    {
        var cfg = Ready();
        if (scenario == 1) cfg.LiveReadScopeVerified = false;
        var handler = new Handler(_ => scenario == 2 ? Page(1, 1, wrongAccount:true) :
            scenario == 3 ? Page(1, 1, fractional:true) : scenario == 4 ? Page(1, 501) :
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"status\":\"success\",\"data\":[]}") });
        using var http = new HttpClient(handler);
        var poller = new SePayReadOnlyTransactionPoller(http, Options.Create(cfg), Options.Create(Bank()), new Clock());
        await Assert.ThrowsAsync<ExternalProviderException>(() => poller.ReadDayAsync(new DateOnly(2026,12,28), default));
        Assert.Equal(scenario == 1 ? 0 : 1, handler.Requests);
    }
}

[Collection("DecorexPostgres")]
public sealed class SePayPollingPipelineTests(DecorexApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public Task InitializeAsync() => factory.ResetToCleanSeedAsync();
    public Task DisposeAsync() => Task.CompletedTask;
    private sealed class Poller(DateOnly today, SePayWebhookPayload initialPayload) : ISePayTransactionPoller
    {
        public bool Enabled => true;
        public string CursorKey => "sepay-oauth-poll:test";
        public DateOnly StartDateVietnam => today.AddDays(-1);
        public SePayWebhookPayload Payload { get; set; } = initialPayload;
        public Task<IReadOnlyList<SePayWebhookPayload>> ReadDayAsync(DateOnly dayVietnam, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<SePayWebhookPayload>>(dayVietnam == today ? new[] { Payload } : Array.Empty<SePayWebhookPayload>());
    }

    [Fact]
    public async Task SePayPolling_ProcessesVerifiedInboundOnceAndSharesWebhookDedupIdentity()
    {
        using var guest = factory.CreateClient();
        var authResp = await guest.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(DevelopmentDataSeeder.Customer1Email, DevelopmentDataSeeder.DevPassword, false));
        authResp.EnsureSuccessStatusCode();
        var auth = await authResp.Content.ReadFromJsonAsync<AuthResponse>(Json);
        using var buyer = factory.CreateClient();
        buyer.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        var addresses = await buyer.GetFromJsonAsync<List<CustomerAddressDto>>("/api/v1/addresses", Json);
        var prod = await guest.GetFromJsonAsync<ProductDetailDto>("/api/v1/catalog/products/sunflower-crochet-bouquet", Json);
        var orderResp = await buyer.PostAsJsonAsync("/api/v1/orders", new PlaceOrderRequest(addresses![0].Id, BuyNowItem: new BuyNowItemInput(prod!.Variants[0].Id, 1)));
        orderResp.EnsureSuccessStatusCode();
        var order = (await orderResp.Content.ReadFromJsonAsync<OrderDetailDto>(Json))!;
        var due = order.Obligations.Single(o => o.Status == ObligationStatus.Pending);
        var vnt = DateTime.UtcNow.AddHours(7);
        var today = DateOnly.FromDateTime(vnt);
        const string account = "0071000888888";
        var payload = new SePayWebhookPayload("987654321", "in", due.AmountVnd, due.PaymentReference, "Vietcombank", account,
            vnt.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), due.PaymentReference, "BANK-REF-987654321");
        var poller = new Poller(today,payload);
        var livePayment = new SePayPaymentAdapter(Options.Create(new ProviderOptions { SePayWebhookSecret = "read-only-test-secret" }),
            Options.Create(new LiveProviderSettings { SePayBankAccountNumber = account, SePayBankCode = "VCB" }));
        using var scope = factory.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDbContext>();
        var settings = await db.StoreSettings.SingleAsync();
        settings.PaymentProviderMode = "SePay";
        settings.PaymentProviderVerified = true;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var checkout = ActivatorUtilities.CreateInstance<CheckoutPaymentShippingService>(sp, livePayment);
        var ops = ActivatorUtilities.CreateInstance<OperationalMaintenanceService>(sp, livePayment, checkout, poller);
        Assert.Equal(0, await ops.ReconcileObservedPaymentsAsync(default)); // complete yesterday and advance only closed-date cursor
        Assert.Equal(1, await ops.ReconcileObservedPaymentsAsync(default));
        Assert.Equal(0, await ops.ReconcileObservedPaymentsAsync(default)); // current day scanned again; existing numeric ID is duplicate
        var webhook = await checkout.ProcessSePayWebhookAsync("Apikey read-only-test-secret",payload,default);
        Assert.True(webhook.DuplicateIgnored);
        db.ChangeTracker.Clear();
        Assert.Equal(due.AmountVnd, (await db.Orders.AsNoTracking().SingleAsync(o=>o.Id==order.Id)).PaidAmountVnd);
        Assert.Single(await db.PaymentTransactions.AsNoTracking().Where(t=>t.OrderId==order.Id && t.ProviderTransactionId==payload.Id).ToListAsync());
        var cursor = await db.ScheduledJobStates.AsNoTracking().SingleAsync(s=>s.JobKey==poller.CursorKey);
        Assert.Equal(today.AddDays(-1).ToString("yyyy-MM-dd"), cursor.LastProcessedPeriodKey);
        Assert.Null(cursor.LeaseOwner);
        poller.Payload = payload with { Id = "987654322", AccountNumber = "0099999999" };
        await Assert.ThrowsAsync<ExternalProviderException>(()=>ops.ReconcileObservedPaymentsAsync(default));
        Assert.False(await db.WebhookEvents.AsNoTracking().AnyAsync(w=>w.ExternalEventId=="987654322"));
    }
}
